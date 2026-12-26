using System.Numerics;
using LiteNetLib.Utils;
using Maxy;
using Maxy.Networking;

static void Check(bool value, string label)
{
    if (!value) throw new InvalidOperationException(label);
    Console.WriteLine($"PASS {label}");
}

static ulong Schema<T>() where T : IReplicatedComponent => T.SchemaId;
Check(Schema<Stats>() == Stats.NetworkSchema && Schema<Stats>() != Schema<Marker>(), "stable component schema interface");

var source = new Stats();
var target = new Stats();
var writer = new NetDataWriter();
source.SetValues();
source.WriteSnapshot(writer, true);
int size = writer.Length;
source.WriteSnapshot(writer, false);
Check(writer.Length == 2 * size - 4, "private field absent in non-owner packet");
var reader = new NetDataReader(writer);
Check(target.TryReadSnapshot(reader, true) && reader.Position == size && target.EqualPublic(source) && target.Ammo == 41,
    "partial declarations, private setters and vector snapshot");
Check(target.TryReadSnapshot(reader, false) && reader.EndOfData && target.EqualPublic(source) && target.Ammo == 0,
    "concatenated snapshot and authority loss");
writer.Reset();
source.WriteSnapshot(writer, true);
for (int length = 0; length < size; length++)
{
    var shortPacket = new NetDataReader(writer.CopyData()[..length]);
    if (target.TryReadSnapshot(shortPacket, true) || shortPacket.Position != 0 || target.Ammo != 0)
        throw new Exception($"Invalid truncation {length}");
}
Console.WriteLine("PASS every snapshot truncation rejected without side effects");
source.ZSpeed = float.NaN;
writer.Reset();
source.WriteSnapshot(writer, true);
reader = new NetDataReader(writer);
Check(!target.TryReadSnapshot(reader, true) && reader.Position == 0 && target.Ammo == 0 && float.IsFinite(target.ZSpeed),
    "malformed final field cannot apply earlier fields");

writer.Reset();
Stats.WriteShootRpc(writer, new(2,3,4), true);
reader = new NetDataReader(writer);
Check(!target.TryInvokeServerRpc(reader, false) && reader.Position == 0 && target.Calls == 0,
    "server denies unowned RPC");
Check(target.TryInvokeServerRpc(reader, true) && reader.EndOfData && target.Calls == 1 && target.Aim == new Vector3(2,3,4),
    "typed owner RPC");
var valid = writer.CopyData();
foreach (byte[] bad in new byte[][] { [], [0], [99,0], valid[..^1], [..valid, 0], [..valid[..^1], 2] })
{
    var packet = new NetDataReader(bad);
    if (target.TryInvokeServerRpc(packet, true) || packet.Position != 0 || target.Calls != 1)
        throw new Exception("Malformed RPC dispatched");
}
writer.Reset();
Stats.WriteShootRpc(writer, new(float.PositiveInfinity,2,3), true);
Check(!target.TryInvokeServerRpc(new(writer), true) && target.Calls == 1, "RPC length, ID, bool and finite values");
writer.Reset();
Stats.WritePickupRpc(writer);
Check(target.TryInvokeServerRpc(new(writer), true) && target.Calls == 2, "parameterless RPC");

public partial class Stats : Component
{
    [Replicated] public bool Alive;
    [Replicated(OwnerOnly = true)] public int Ammo { get; private set; }
    [Replicated] public float ZSpeed;
    [Replicated] public Vector2 Velocity;
    [Replicated] public Vector4 Color;
    [Replicated] public Guid Team;
    [Replicated] public Quaternion Rotation;
    [Replicated] private ulong sequence;

    public int Calls;
    public Vector3 Aim;
    public void SetValues()
    {
        Alive = true;
        Ammo = 41;
        ZSpeed = 2.5f;
        Velocity = new(1,-2);
        Color = new(1,2,3,4);
        Team = Guid.NewGuid();
        Rotation = Quaternion.Identity;
        sequence = ulong.MaxValue;
    }
    public bool EqualPublic(Stats other) => Alive == other.Alive && ZSpeed == other.ZSpeed &&
        Velocity == other.Velocity && Color == other.Color && Team == other.Team &&
        Rotation == other.Rotation && sequence == other.sequence;
}

public partial class Stats
{
    [ServerRpc(1)] private void Pickup() => Calls++;
    [ServerRpc(2)] private void Shoot(Vector3 direction, bool held)
    {
        if (held) Calls++;
        Aim = direction;
    }
}

public partial class Marker : Component
{
    [Replicated] public int Value;
}
