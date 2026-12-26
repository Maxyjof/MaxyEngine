using System.Numerics;
using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>Ordered local bone transforms. RigId identifies the skeleton and its exact bone order.</summary>
public sealed class NetworkSkeleton : SceneReplica, IReplicatedComponent, ISyncStream
{
    public static ulong SchemaId => 0x4D415859424F4E01;
    public const int MaxBones = 96;
    private Guid sceneId;
    public override Guid SceneId
    {
        get => sceneId;
        set
        {
            if (Tick >= 0 && value != sceneId)
                throw new InvalidOperationException("Scene bindings cannot change after the first pose.");
            sceneId = value;
        }
    }
    public Guid RigId { get; private set; }
    public override int Tick { get; protected set; } = -1;
    public int Count => IsSource ? encoded.Length : pose.Length;
    long ISyncStream.Revision => Tick;

    private readonly record struct Bone(Vector3 Offset, Quaternion Rotation);
    private readonly record struct Packed(short X, short Y, short Z, uint Rotation);
    private Packed[] encoded = [];
    private int[] changed = [];
    private Bone[] pose = [], previous = [], destination = [];
    private float elapsed, duration;

    /// <summary>Sample in skeleton order. Bone offsets use metres. Replicate world root motion separately.</summary>
    public bool Capture(int tick, Guid rigId, ReadOnlySpan<Transform> bones)
    {
        if (Tick >= 0 && !IsSource) throw new InvalidOperationException("A replica cannot capture poses.");
        if (rigId == Guid.Empty || bones.Length is < 1 or > MaxBones)
            throw new ArgumentException("A valid rig needs a stable ID and 1–96 bones.");
        if (Tick >= 0 && (rigId != RigId || bones.Length != Count))
            throw new InvalidOperationException("Spawn a new channel when replacing the skeleton.");
        Span<Packed> staging = stackalloc Packed[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            var bone = bones[i];
            if (bone == null || bone.Entity.IsDestroyed) throw new ArgumentException("Missing bone.");
            var p = bone.Position;
            staging[i] = new(Offset(p.X), Offset(p.Y), Offset(p.Z), Pack(bone.Rotation));
        }
        if (!Due(tick)) return false;
        if (Tick < 0)
        {
            RigId = rigId;
            encoded = new Packed[bones.Length];
            changed = new int[bones.Length];
        }
        bool dirty = false;
        for (int i = 0; i < Count; i++)
        {
            if (Tick >= 0 && staging[i] == encoded[i]) continue;
            encoded[i] = staging[i];
            changed[i] = tick;
            dirty = true;
        }
        if (dirty) Tick = tick;
        return dirty;
    }

    /// <summary>Apply the interpolated local pose. Does not reparent, rescale or change the world root.</summary>
    public bool ApplyTo(Guid rigId, ReadOnlySpan<Transform> bones)
    {
        if (IsSource || Tick < 0 || rigId != RigId || bones.Length != Count) return false;
        foreach (var bone in bones)
            if (bone == null || bone.Entity.IsDestroyed) return false;
        for (int i = 0; i < Count; i++)
        {
            bones[i].Position = pose[i].Offset;
            bones[i].Rotation = pose[i].Rotation;
        }
        return true;
    }

    public override void Update(float deltaSeconds)
    {
        if (elapsed >= duration || !float.IsFinite(deltaSeconds) || deltaSeconds <= 0) return;
        elapsed = Math.Min(duration, elapsed + deltaSeconds);
        float t = elapsed / duration;
        for (int i = 0; i < Count; i++)
            pose[i] = new(Vector3.Lerp(previous[i].Offset, destination[i].Offset, t),
                Quaternion.Slerp(previous[i].Rotation, destination[i].Rotation, t));
    }

    public void WriteSnapshot(NetDataWriter writer, bool isOwner) => WriteSince(writer, -1);

    public void WriteSince(NetDataWriter packet, long baseline)
    {
        if (!IsSource || Tick < 0) throw new InvalidOperationException("Capture a pose before sending.");
        int edits = 0;
        foreach (var last in changed)
            if (last > baseline) edits++;
        bool full = baseline < 0 || baseline >= Tick || edits * 11 >= Count * 10;
        packet.Put(RigId);
        packet.Put(SceneId);
        packet.Put(Tick);
        packet.Put(full ? -1 : (int)baseline);
        packet.Put((byte)Count);
        packet.Put((byte)(full ? Count : edits));
        for (int i = 0; i < Count; i++)
        {
            if (!full && changed[i] <= baseline) continue;
            if (!full) packet.Put((byte)i);
            var p = encoded[i];
            packet.Put(p.X);
            packet.Put(p.Y);
            packet.Put(p.Z);
            packet.Put(p.Rotation);
        }
    }

    public bool TryReadSnapshot(NetDataReader reader, bool isOwner)
    {
        if (IsSource || reader.AvailableBytes < 42) return false;
        var rig = reader.GetGuid();
        var scene = reader.GetGuid();
        int tick = reader.GetInt(), baseline = reader.GetInt();
        int count = reader.GetByte(), edits = reader.GetByte();
        bool full = baseline == -1;
        if (rig == Guid.Empty || count is < 1 or > MaxBones || edits < 1 || edits > count ||
            tick < 0 || baseline < -1 || (full ? edits != count : baseline != Tick || tick <= baseline) ||
            reader.AvailableBytes != edits * (full ? 10 : 11) ||
            Tick >= 0 && (RigId != rig || Count != count || SceneId != scene || tick < Tick)) return false;

        // Stage the entire packet so a bad final bone cannot partially mutate the pose.
        Span<Bone> staging = stackalloc Bone[count];
        if (!full) destination.CopyTo(staging);
        int last = -1;
        for (int j = 0; j < edits; j++)
        {
            int i = full ? j : reader.GetByte();
            if (i <= last || i >= count) return false;
            last = i;
            var position = new Vector3(reader.GetShort(), reader.GetShort(), reader.GetShort()) * .001f;
            if (!Unpack(reader.GetUInt(), out var rotation)) return false;
            staging[i] = new(position, rotation);
        }
        if (tick == Tick) return true; // Same state resent to announce ownership.
        if (Tick < 0)
        {
            RigId = rig;
            SceneId = scene;
            pose = staging.ToArray();
            previous = new Bone[count];
            destination = new Bone[count];
        }
        elapsed = 0;
        duration = Tick < 0 ? 0 : Math.Min(6, tick - Tick) / (float)Motor.TickRate;
        pose.CopyTo(previous, 0);
        staging.CopyTo(destination);
        Tick = tick;
        return true;
    }

    bool IReplicatedComponent.TryInvokeServerRpc(NetDataReader reader, bool isOwner) => false;
    bool IReplicatedComponent.TryInvokeClientRpc(NetDataReader reader) => false;

    private static short Offset(float metres)
    {
        float millimetres = MathF.Round(metres * 1000);
        if (!float.IsFinite(millimetres) || millimetres is < short.MinValue or > short.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(metres), "Local bone offset exceeds signed 16-bit millimetres.");
        return (short)millimetres;
    }

    // Canonicalize the omitted component to positive. The other three fit in ±1/sqrt(2).
    private const float Scale = 511 * 1.41421356237f;

    private static uint Pack(Quaternion rotation)
    {
        Span<float> components = stackalloc float[] { rotation.X, rotation.Y, rotation.Z, rotation.W };
        int largest = 0;
        for (int i = 1; i < 4; i++)
            if (MathF.Abs(components[i]) > MathF.Abs(components[largest])) largest = i;
        uint result = (uint)largest;
        float scale = MathF.CopySign(Scale, components[largest]);
        for (int i = 0; i < 4; i++)
            if (i != largest) result = result << 10 | (uint)Math.Clamp(511 + (int)MathF.Round(scale * components[i]), 0, 1022);
        return result;
    }

    private static bool Unpack(uint packed, out Quaternion rotation)
    {
        rotation = default;
        int largest = (int)(packed >> 30);
        Span<float> components = stackalloc float[4];
        float square = 0;
        for (int i = 3; i >= 0; i--)
        {
            if (i == largest) continue;
            int v = (int)(packed & 1023);
            if (v == 1023) return false;
            float f = (v - 511) / Scale;
            components[i] = f;
            square += f * f;
            packed >>= 10;
        }
        if (square > .754f) return false;
        components[largest] = MathF.Sqrt(1 - square);
        rotation = new(components[0], components[1], components[2], components[3]);
        return true;
    }
}
