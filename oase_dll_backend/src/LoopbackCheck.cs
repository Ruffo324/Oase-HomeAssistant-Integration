using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace OaseBridge;

// Independently authored loopback fixture. Explicit offline-test only; not a device simulator exposed by the API.
public static class LoopbackCheck
{
    public static async Task Run(OriginalLibraries dll)
    {
        var certDir = Path.Combine(Path.GetTempPath(), "oase-offline-" + Guid.NewGuid());
        try
        {
            foreach (var operation in new[] { "state", "socket", "dimmer", "bad-password", "timeout" })
            {
                using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                var port = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(operation == "timeout" ? 1 : 8));
                var ct = deadline.Token;
                var fixture = Task.Run(async () =>
                {
                    var received = await udp.ReceiveAsync(ct);
                    var callback = dll.Parse(received.Buffer);
                    if (callback.Type != 0x1400 || callback.Payload.Length != 3) throw new InvalidDataException();
                    if (operation == "timeout") return;
                    await udp.SendAsync(dll.Frame(callback.Transaction, 0x14FF, new byte[] { 1, 0 }), received.RemoteEndPoint, ct);
                    using var tcp = new TcpClient();
                    await tcp.ConnectAsync(IPAddress.Loopback, BinaryPrimitives.ReadUInt16LittleEndian(callback.Payload.AsSpan(1)), ct);
                    using var tls = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
                    await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "com.oase.easycontrol", EnabledSslProtocols = SslProtocols.Tls12 }, ct);
                    var auth = await Read(dll, tls, ct);
                    if (auth.Type != 0x9F00 || !auth.Payload.SequenceEqual(dll.Encode(dll.NewPacket("CheckDevicePasswordRequest", ("Password", "loopback-only"))))) throw new InvalidDataException();
                    await tls.WriteAsync(dll.Frame(auth.Transaction, 0x9FFF, new byte[] { operation == "bad-password" ? (byte)0 : (byte)1 }), ct);
                    if (operation == "bad-password") return;
                    var request = await Read(dll, tls, ct);
                    byte[] response;
                    if (operation == "state")
                    {
                        if (request.Type != 0xC500) throw new InvalidDataException();
                        response = new byte[] { 4, 0, 0, 0, 0, 0, 0, 0, 0, 101, 5, 255, 0, 255, 255, 137 };
                    }
                    else
                    {
                        if (request.Type != 0xC400 || request.Payload[11] != (operation == "socket" ? 1 : 4) || request.Payload[12] != (operation == "socket" ? 255 : 137)) throw new InvalidDataException();
                        response = new byte[] { 1 };
                    }
                    await tls.WriteAsync(dll.Frame(request.Transaction, (ushort)(request.Type | 255), response), ct);
                }, ct);
                try
                {
                    var result = await DeviceTransport.Execute(dll, new DeviceRequest("127.0.0.1", "loopback-only", 1, true, 137), operation is "timeout" or "bad-password" ? "state" : operation, certDir, ct, port, 0);
                    if (operation is "timeout" or "bad-password") throw new InvalidOperationException("failure expected");
                    if (operation == "state" && (result is not DeviceState state || state.Dimmer != 137 || !state.Sockets.SequenceEqual(new[] { true, false, true, true }))) throw new InvalidDataException();
                }
                catch (UnauthorizedAccessException) when (operation == "bad-password") { }
                catch (OperationCanceledException) when (operation == "timeout") { }
                await fixture;
            }
            var pfx = Path.Combine(certDir, "callback.pfx");
            if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(pfx) != (UnixFileMode.UserRead | UnixFileMode.UserWrite)) throw new InvalidDataException();
            Console.WriteLine("PASS loopback UDP callback/TLS/password/state/socket/dimmer; rejected password and bounded timeout; private persistent certificate.");
        }
        finally { if (Directory.Exists(certDir)) Directory.Delete(certDir, true); }
    }
    static async Task<(byte Transaction, ushort Type, byte[] Payload)> Read(OriginalLibraries dll, Stream stream, CancellationToken ct)
    {
        var header = new byte[16];
        await stream.ReadExactlyAsync(header, ct);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4,4));
        if (size > 65536) throw new InvalidDataException();
        var raw = new byte[16 + (int)size];
        header.CopyTo(raw, 0);
        await stream.ReadExactlyAsync(raw.AsMemory(16), ct);
        return dll.Parse(raw);
    }
}
