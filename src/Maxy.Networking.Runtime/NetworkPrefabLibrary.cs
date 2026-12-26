using System.Security.Cryptography;
using Maxy.Networking;

namespace Maxy.Runtime;

/// <summary>Project-local snapshots. Loading is explicit so offline projects don't scan multiplayer assets.</summary>
public sealed class NetworkPrefabLibrary
{
    private readonly IGameModule module;
    private readonly Dictionary<Guid, PrefabSnapshot> assets = [];

    private NetworkPrefabLibrary(IGameModule module) => this.module = module;

    public static NetworkPrefabLibrary Load(string projectRoot, IGameModule module, NetworkTypes types)
    {
        var library = new NetworkPrefabLibrary(module);
        // Use exactly the same set of assets for runtime discovery and export.
        foreach (string path in PackagePlan.PrefabFiles(projectRoot).Order(StringComparer.Ordinal))
        {
            using var file = File.OpenRead(path);
            var key = new Guid(SHA256.HashData(file).AsSpan(0, 16));
            var asset = PrefabSnapshot.Load(path, module);
            var template = asset.Instantiate(new Document([]), module);
            if (template.Items.Any(n => !module.CanNetwork(template, n) || module.Prefabs.Any(p => p.Kind == n.Kind && p.Unique)))
                throw new InvalidDataException($"网络预制体 {Path.GetFileName(path)} 包含专用角色或唯一对象。");
            var root = template.Items[0];
            types.AddPrefab(Path.GetFileNameWithoutExtension(path), key, asset.Count, root.Rotation, root.Scaling);
            library.assets.TryAdd(key, asset);
        }
        return library;
    }

    internal Node[] Instantiate(NetworkPrefab prefab)
    {
        if (!assets.TryGetValue(prefab.PrefabId, out var asset))
            throw new InvalidDataException("网络预制体与项目目录不符。");
        // Deep-copy authored component data before assigning stable child ids in file order.
        var nodes = asset.Instantiate(new Document([]), module).Items;
        var ids = new Dictionary<Guid, Guid>(nodes.Length);
        for (int i = 0; i < nodes.Length; i++)
            ids.Add(nodes[i].Id, i == 0 ? prefab.Entity.Id : ChildId(prefab.Entity.Id, i));
        for (int i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            nodes[i] = node with
            {
                Id = ids[node.Id], Parent = node.Parent is Guid id ? ids[id] : null,
                Inactive = i != 0 && node.Inactive, Network = null
            };
        }
        return nodes;
    }

    private static Guid ChildId(Guid instance, int index)
    {
        Span<byte> input = stackalloc byte[20];
        instance.TryWriteBytes(input);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(input[16..], index);
        return new Guid(SHA256.HashData(input).AsSpan(0, 16));
    }
}
