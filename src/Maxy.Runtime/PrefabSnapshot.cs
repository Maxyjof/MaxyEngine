using System.Numerics;

namespace Maxy.Runtime;

/// <summary>A portable, detached subtree. The root keeps its local TRS and no external parent.
/// Instances never share component state with the source, this snapshot, or each other.</summary>
public sealed class PrefabSnapshot
{
    readonly Document data;
    public Node Root => Copy(data.Items[0]);
    public int Count => data.Items.Length;

    PrefabSnapshot(Document source, IGameModule module)
    {
        source.Validate();
        if (source.Items.Count(n => n.Parent == null) != 1)
            throw new InvalidDataException("预制体必须恰好包含一个根对象。");
        var kinds = module.Prefabs.ToDictionary(p => p.Kind);
        foreach (var n in source.Items)
        {
            if (!kinds.ContainsKey(n.Kind))
                throw new InvalidDataException($"当前项目不支持对象类型 {n.Kind}。");
            if (n.Script != "" && !module.Scripts.Contains(n.Script))
                throw new InvalidDataException($"当前项目缺少脚本 {n.Script}。");
        }
        Playback.ValidateComponents(module, source);
        data = new([.. source.Items.OrderBy(n => n.Parent.HasValue)]);
    }

    static Node Copy(Node n) => n with
    {
        SnapshotSource = null,
        Parameters = new(n.Parameters),
        DisabledComponents = new(n.DisabledComponents),
        TypedComponents = n.CopyTypedComponents(),
        Components = n.Components.ToDictionary(pair => pair.Key, pair => new Dictionary<string, float>(pair.Value))
    };

    public static PrefabSnapshot Capture(Document scene, Guid rootId, IGameModule module)
    {
        scene.Validate();
        var children = scene.Items.ToLookup(n => n.Parent);
        var root = scene.Items.SingleOrDefault(n => n.Id == rootId)
            ?? throw new InvalidDataException("找不到所选根对象。");
        var nodes = new List<Node> { Copy(root) with { Parent = null } };
        for (int i = 0; i < nodes.Count; i++)
            nodes.AddRange(children[nodes[i].Id].Select(Copy));
        return new(new([.. nodes]), module);
    }

    public static PrefabSnapshot Load(string path, IGameModule module) => new(Document.Load(path), module);
    public void Save(string path) => data.Save(path);

    /// <summary>Returns a new scene, root appended first. The original scene is unchanged on failure.</summary>
    public Document Instantiate(Document target, IGameModule module, Vector3 offset = default)
    {
        target.Validate();
        var ids = data.Items.ToDictionary(n => n.Id, _ => Guid.NewGuid());
        var added = data.Items.Select(n => Copy(n) with
        {
            Id = ids[n.Id],
            Parent = n.Parent is Guid id ? ids[id] : null
        }).ToArray();
        var pos = added[0].Translation + offset;
        added[0] = added[0] with { X = pos.X, Y = pos.Y, Z = pos.Z };
        Document next = new([.. target.Items, .. added]);
        next.Validate();
        foreach (var p in module.Prefabs)
            if (p.Unique && next.Items.Count(n => n.Kind == p.Kind) > 1)
                throw new InvalidDataException($"{p.Title} 只能有一个。");
        Playback.ValidateComponents(module, next);
        module.Validate(next);
        return next;
    }
}
