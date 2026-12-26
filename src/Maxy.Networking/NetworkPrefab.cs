using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Maxy.Networking;

/// <summary>Prefab identity is a local catalogue entry. Never accept a path or type name from the wire.</summary>
public sealed partial class NetworkTypes
{
    internal readonly Dictionary<string, PrefabDefinition> Prefabs = new(StringComparer.OrdinalIgnoreCase);
    internal readonly record struct PrefabDefinition(Guid Key, int Nodes, Quaternion Rotation, Vector3 Scale);

    public NetworkTypes AddPrefab(string name, Guid contentId, int nodes, Quaternion rotation, Vector3 scale)
    {
        if (string.IsNullOrWhiteSpace(name) || contentId == Guid.Empty || nodes is < 1 or > 2048 ||
            !float.IsFinite(rotation.LengthSquared()) || rotation.LengthSquared() < 1e-16f ||
            !NetworkPrefab.ValidScale(scale))
            throw new ArgumentException("Invalid prefab descriptor.");
        if (Prefabs.Count == 0) Add<NetworkPrefab>();
        Prefabs.Add(name, new(contentId, nodes, rotation, scale));
        return this;
    }

    private string PrefabSignature()
    {
        if (Prefabs.Count == 0) return "";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var pair in Prefabs.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(pair.Key));
            hash.AppendData(pair.Value.Key.ToByteArray());
        }
        return "/" + Convert.ToHexString(hash.GetHashAndReset().AsSpan(0, 16));
    }
}

public sealed partial class GameServer
{
    private readonly Dictionary<string, NetworkTypes.PrefabDefinition> prefabs;
    public IEnumerable<string> PrefabNames => prefabs.Keys;
    public int PrefabNodeBudget { get; set; } = 2048;

    /// <summary>Creates an instance of a registered visual hierarchy. Owner is optional and never grants spawn authority.</summary>
    public NetworkPrefab SpawnPrefab(string name, Vector3 position, Guid owner = default,
        float visibilityRange = 0, Quaternion? rotation = null, Vector3? scale = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!prefabs.TryGetValue(name, out var definition)) throw new KeyNotFoundException($"未注册的网络预制体 {name}");
        if (owner != Guid.Empty && !active.Values.Any(s => s.Pawn.Entity.Id == owner && s.MapDeadline == 0))
            throw new ArgumentException("Owner must be an active player.", nameof(owner));
        if (!float.IsFinite(visibilityRange) || visibilityRange < 0) throw new ArgumentOutOfRangeException(nameof(visibilityRange));
        int remaining = Math.Min(PrefabNodeBudget, 2048) - definition.Nodes;
        foreach (var entity in Objects.Entities)
            if (entity.GetComponent<NetworkPrefab>() is { } instance) remaining -= instance.Nodes;
        if (remaining < 0) throw new InvalidOperationException("网络预制体超出当前场景的节点预算。");

        var result = Objects.Spawn<NetworkPrefab>(owner);
        try
        {
            result.Initialize(definition, visibilityRange);
            result.Capture(Tick, position, rotation ?? definition.Rotation, scale ?? definition.Scale);
            return result;
        }
        catch { result.Entity.Destroy(); throw; }
    }

    public bool DespawnPrefab(Guid id)
    {
        if (Objects.Find<NetworkPrefab>(id) is not { } instance) return false;
        instance.Entity.Destroy();
        return true;
    }

    private void DespawnMapPrefabs()
    {
        if (prefabs.Count == 0) return;
        foreach (var entity in Objects.Entities.ToArray())
            if (entity.GetComponent<NetworkPrefab>() != null) entity.Destroy();
    }
}

/// <summary>Replicates a root pose. Children are instantiated from trusted local assets.</summary>
public sealed partial class NetworkPrefab : NetworkPose
{
    [Replicated] public override Guid SceneId { get; set; }
    [Replicated] public Guid PrefabId { get; private set; }
    [Replicated] public override int Tick { get; protected set; } = -1;
    [Replicated] public override Vector3 Position { get; protected set; }
    [Replicated] public override Quaternion Rotation { get; protected set; } = Quaternion.Identity;
    [Replicated] public override Vector3 Scale { get; protected set; } = Vector3.One;
    internal int Nodes { get; private set; }

    internal void Initialize(NetworkTypes.PrefabDefinition definition, float visibilityRange)
    {
        SceneId = Entity.Id;
        PrefabId = definition.Key;
        Nodes = definition.Nodes;
        VisibilityRange = visibilityRange;
    }

    internal static bool ValidScale(Vector3 scale) => Finite(scale) && scale.X > 0 && scale.Y > 0 && scale.Z > 0;

    public bool Capture(int tick, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (Nodes == 0) throw new InvalidOperationException("Only the server can drive a prefab.");
        if (!ValidScale(scale)) throw new ArgumentOutOfRangeException(nameof(scale));
        return CapturePose(tick, position, rotation, scale);
    }
}
