using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.Loader;

namespace OaseBridge;

// Only glue: all packet/scene encoding and decoding stays in user-supplied DLLs.
public sealed class OriginalLibraries
{
    readonly AssemblyLoadContext context = new("oase-private", isCollectible: false);
    Assembly? domain, networking;
    object? counter;
    public bool Ready { get; private set; }
    public string Error { get; private set; } = "missing_libraries";
    public OriginalLibraries(string directory)
    {
        var root = Path.GetFullPath(directory);
        context.Resolving += (_, name) =>
        {
            var file = Path.Combine(root, name.Name + ".dll");
            return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
        };
        if (!new[] { "Oase.Domain.dll", "Oase.Networking.dll" }.All(n => File.Exists(Path.Combine(root, n)))) return;
        try
        {
            domain = context.LoadFromAssemblyPath(Path.Combine(root, "Oase.Domain.dll"));
            networking = context.LoadFromAssemblyPath(Path.Combine(root, "Oase.Networking.dll"));
            counter = Activator.CreateInstance(networking.GetType("Oase.Networking.Communication.TransactionCounter", true)!);
            // Exercise the required vendor API at readiness, not just File.Exists.
            _ = Encode(NewPacket("GetLiveSceneRequest", ("IdType", 4), ("Id", 0u)));
            var sample = Frame(1, 0xC500, new byte[] { 4, 0, 0, 0, 0 });
            _ = Parse(sample);
            _ = Encode(NewPacket("RequestTcpConnectionRequest", ("Port", (ushort)5999), ("Encryption", 0)));
            _ = Encode(NewPacket("CheckDevicePasswordRequest", ("Password", "")));
            _ = Encode(Command(4, 0));
            _ = Decode("CheckDevicePasswordReply", new byte[] { 1 });
            _ = Decode("SetLiveSceneReply", new byte[] { 1 });
            _ = State(new byte[] { 4, 0, 0, 0, 0, 0, 0, 0, 0, 101, 5, 0, 0, 0, 0, 0 });
            Ready = true;
            Error = "";
        }
        catch { Error = "incompatible_libraries"; }
    }
    public Type Type(string name) => domain!.GetType("Oase.Domain." + name, true)!;
    public object New(string name) => Activator.CreateInstance(Type(name))!;
    public object NewPacket(string name, params (string Name, object Value)[] values)
    {
        var packet = New("Packets." + name);
        foreach (var (key, value) in values) Set(packet, key, value);
        return packet;
    }
    public static object Get(object obj, string name) => obj.GetType().GetProperty(name)!.GetValue(obj)!;
    public static void Set(object obj, string name, object value)
    {
        var p = obj.GetType().GetProperty(name)!;
        p.SetValue(obj, p.PropertyType.IsEnum ? Enum.ToObject(p.PropertyType, value) : value);
    }
    public static object Invoke(object obj, string method, params object[] args) => obj.GetType().GetMethod(method)!.Invoke(obj, args)!;
    public byte[] Encode(object packet) => (byte[])Invoke(packet, "ToByteArray");
    public ushort PacketType(object packet) => Convert.ToUInt16(Get(packet, "PacketType"));
    public object Decode(string name, byte[] payload)
    {
        var packet = New("Packets." + name);
        if (Invoke(packet, "ReadFrom", payload).ToString() != "Success") throw new InvalidDataException();
        return packet;
    }
    public IDisposable TakeTransaction(out byte value)
    {
        var transaction = Invoke(counter!, "Take");
        value = Convert.ToByte(Get(transaction, "Value"));
        return (IDisposable)transaction;
    }
    public byte[] Frame(byte transaction, ushort type, byte[] payload)
    {
        var frame = New("Packets.ONetV2Packet");
        Set(frame, "TransactionNumber", transaction);
        Set(frame, "PacketType", type);
        Set(frame, "Data", payload);
        return Encode(frame);
    }
    public (byte Transaction, ushort Type, byte[] Payload) Parse(byte[] bytes)
    {
        // Bound and validate before the vendor parser, which can accept truncated payloads.
        if (bytes.Length < 16 || bytes[8] != 2 || bytes[12] != 0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4,4)) != bytes.Length - 16 || bytes.Length > 65552) throw new InvalidDataException();
        var frame = New("Packets.ONetV2Packet");
        Invoke(frame, "ReadByteArray", bytes);
        return (Convert.ToByte(Get(frame, "TransactionNumber")), Convert.ToUInt16(Get(frame, "PacketType")), (byte[])Get(frame, "Data"));
    }
    public object Query() => NewPacket("GetLiveSceneRequest", ("IdType", 4), ("Id", 0u));
    public object Command(int channel, byte power)
    {
        var scene = New("TransferObjects.GardenFmMasterSocketSceneSet");
        Set(scene, "Socket", channel);
        Set(scene, "Power", Activator.CreateInstance(Type("TransferObjects.OnetByte"), power, true)!);
        return NewPacket("SetLiveSceneRequest", ("IdType", 4), ("Id", 0u), ("Countdown", 0u), ("Scene", scene));
    }
    public DeviceState State(byte[] payload)
    {
        var reply = Decode("GetLiveSceneReply", payload);
        if (Convert.ToInt32(Get(reply, "IdType")) != 4 || Convert.ToUInt32(Get(reply, "Id")) != 0) throw new InvalidDataException();
        var scene = Get(reply, "Scene");
        if (scene.GetType() != Type("TransferObjects.GardenFmMasterSocketSceneGet")) throw new InvalidDataException();
        return new DeviceState(new[] { "Socket1", "Socket2", "Socket3", "SocketDimmer" }.Select(n => (bool)Get(scene, n)).ToArray(), Convert.ToByte(Get(Get(scene, "DimmerValue"), "OnetValue")));
    }
}

public static class OfflineCheck
{
    public static int Run()
    {
        try
        {
            var dll = new OriginalLibraries(Environment.GetEnvironmentVariable("OASE_DLL_DIR")!);
            if (!dll.Ready) throw new InvalidOperationException(dll.Error);
            static void Check(bool yes) { if (!yes) throw new InvalidOperationException("roundtrip mismatch"); }
            var request = dll.NewPacket("CheckDevicePasswordRequest", ("Password", "offline-test"));
            Check(dll.Encode(request).Length == 64);
            var callbackType = dll.Type("Packets.RequestTcpConnectionRequest");
            Console.WriteLine("Callback API: " + string.Join(", ", callbackType.GetProperties().Select(p => p.Name + ":" + p.PropertyType.Name)));
            var callback = dll.NewPacket("RequestTcpConnectionRequest", ("Port", (ushort)5999), ("Encryption", 0));
            Check(dll.Encode(callback).SequenceEqual(new byte[] { 0, 111, 23 }));
            var query = dll.Query();
            Check(dll.Encode(query).SequenceEqual(new byte[] { 4, 0, 0, 0, 0 }));
            for (int channel = 0; channel <= 4; channel++)
            {
                var command = dll.Command(channel, 137);
                var raw = dll.Encode(command);
                Check(raw.Length == 13 && raw[9] == 100 && raw[11] == channel && raw[12] == 137);
                Check(dll.Encode(dll.Decode("SetLiveSceneRequest", raw)).SequenceEqual(raw));
            }
            using var transaction = dll.TakeTransaction(out var number);
            var encoded = dll.Frame(number, dll.PacketType(query), dll.Encode(query));
            var parsed = dll.Parse(encoded);
            Check(parsed.Transaction == number && parsed.Type == 0xC500 && parsed.Payload.SequenceEqual(dll.Encode(query)));
            // A vendor-created reply is serialized then decoded by the real original Domain DLL.
            var scene = dll.New("TransferObjects.GardenFmMasterSocketSceneGet");
            OriginalLibraries.Set(scene, "Socket1", true);
            OriginalLibraries.Set(scene, "SocketDimmer", true);
            OriginalLibraries.Set(scene, "DimmerValue", Activator.CreateInstance(dll.Type("TransferObjects.OnetByte"), (byte)137, true)!);
            var reply = dll.NewPacket("GetLiveSceneReply", ("IdType", 4), ("Id", 0u), ("Scene", scene));
            var state = dll.State(dll.Encode(reply));
            Check(state.Sockets.SequenceEqual(new[] { true, false, false, true }) && state.Dimmer == 137);
            bool rejected = false;
            try { dll.Parse(encoded[..^1]); } catch (InvalidDataException) { rejected = true; }
            Check(rejected);
            Console.WriteLine("PASS original Domain/Networking DLL: password, callback, query, 5 scene commands, reply/state and framing roundtrip; malformed frame rejected; no device traffic.");
            LoopbackCheck.Run(dll).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("Offline DLL test failed: " + ex); return 1; }
    }
}
