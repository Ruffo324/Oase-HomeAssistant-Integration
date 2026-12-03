using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace OaseBridge;

public static class DeviceTransport
{
    public static async Task<object> Execute(OriginalLibraries dll, DeviceRequest r, string operation, string certDirectory, CancellationToken ct, int udpPort = 5959, int callbackPort = 5999)
    {
        var remote = IPAddress.Parse(r.Host!);
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Connect(remote, udpPort);
        var local = ((IPEndPoint)udp.Client.LocalEndPoint!).Address;
        // Devices reply to the protocol port, not necessarily the ephemeral source port.
        udp.Close();
        using var channel = new UdpClient(new IPEndPoint(local, udpPort == 5959 ? 5959 : 0));
        channel.Connect(remote, udpPort);
        var listener = new TcpListener(local, callbackPort);
        listener.Start(1);
        try
        {
            using var certificate = LoadCertificate(certDirectory);
            using var transaction = dll.TakeTransaction(out var number);
            var callback = dll.NewPacket("RequestTcpConnectionRequest", ("Port", (ushort)((IPEndPoint)listener.LocalEndpoint).Port), ("Encryption", 0));
            await channel.SendAsync(dll.Frame(number, dll.PacketType(callback), dll.Encode(callback)), ct);
            var ack = dll.Parse((await channel.ReceiveAsync(ct)).Buffer);
            if (ack.Transaction != number || ack.Type != 0x14FF || ack.Payload.Length < 1 || ack.Payload[0] != 1) throw new InvalidDataException();
            using var client = await listener.AcceptTcpClientAsync(ct);
            if (((IPEndPoint)client.Client.RemoteEndPoint!).Address.Equals(remote) == false) throw new InvalidDataException();
            using var tls = new SslStream(client.GetStream(), false);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, ct);
            var password = dll.NewPacket("CheckDevicePasswordRequest", ("Password", r.Password!));
            var auth = await Request(dll, tls, password, 0x9FFF, ct);
            var authReply = dll.Decode("CheckDevicePasswordReply", auth);
            if (Convert.ToInt32(OriginalLibraries.Get(authReply, "State")) != 1) throw new UnauthorizedAccessException();
            if (operation == "state") return dll.State(await Request(dll, tls, dll.Query(), 0xC5FF, ct));
            var command = operation == "socket" ? dll.Command(r.Socket!.Value, r.On!.Value ? (byte)255 : (byte)0) : dll.Command(4, (byte)r.Level!.Value);
            var reply = await Request(dll, tls, command, 0xC4FF, ct);
            _ = dll.Decode("SetLiveSceneReply", reply);
            if (reply.Length != 1 || reply[0] != 1) throw new InvalidDataException();
            return new { ok = true };
        }
        finally { listener.Stop(); }
    }

    static async Task<byte[]> Request(OriginalLibraries dll, Stream stream, object packet, ushort expectedType, CancellationToken ct)
    {
        using var transaction = dll.TakeTransaction(out var number);
        await stream.WriteAsync(dll.Frame(number, dll.PacketType(packet), dll.Encode(packet)), ct);
        await stream.FlushAsync(ct);
        var header = new byte[16];
        await stream.ReadExactlyAsync(header, ct);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        if (size > 65536) throw new InvalidDataException();
        var raw = new byte[16 + (int)size];
        header.CopyTo(raw, 0);
        await stream.ReadExactlyAsync(raw.AsMemory(16), ct);
        var reply = dll.Parse(raw);
        if (reply.Transaction != number || reply.Type != expectedType) throw new InvalidDataException();
        return reply.Payload;
    }

    static X509Certificate2 LoadCertificate(string directory)
    {
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "callback.pfx");
        if (File.Exists(file)) return new X509Certificate2(File.ReadAllBytes(file), (string?)null, X509KeyStorageFlags.EphemeralKeySet);
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=com.oase.easycontrol", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("com.oase.easycontrol");
        request.CertificateExtensions.Add(san.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        var bytes = certificate.Export(X509ContentType.Pfx);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var output = new FileStream(file, options)) { output.Write(bytes); }
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return new X509Certificate2(bytes, (string?)null, X509KeyStorageFlags.EphemeralKeySet);
    }
}
