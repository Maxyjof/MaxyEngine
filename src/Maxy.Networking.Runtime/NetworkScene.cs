using Maxy.Networking;

namespace Maxy.Runtime;

/// <summary>Resolve client channel replicas to scene-local transforms, preserving authored parenting and inactive flags.</summary>
public sealed class NetworkScene(NetworkPrefabLibrary? prefabs = null)
{
    private readonly List<NetworkPrefab> visible = [];
    private sealed class Instance(Node[] nodes)
    {
        public Node[] Nodes { get; } = nodes;
        public System.Numerics.Matrix4x4 Pose;
    }
    private readonly Dictionary<Guid, Instance> instances = [];
    private readonly List<Guid> layout = [];
    public int InstanceCount => instances.Count;
    private Document? source;
    private Document visual = new([]);
    private readonly Dictionary<Guid, NetworkPose> poses = [];
    private readonly Dictionary<Guid, NetworkAnimator> animations = [];
    private readonly List<int> indices = [];

    public int PoseCount => poses.Count;
    public int AnimatorCount => animations.Count;

    // Returns true when the mesh cache needs to be rebuilt, including on map changes.
    public bool Update(Document scene, NetworkObjects objects, out Document display)
    {
        bool dirty = !ReferenceEquals(source, scene);
        if (dirty)
        {
            source = scene;
            visual = new Document([.. scene.Items]);
            indices.Clear();
            instances.Clear();
            layout.Clear();
            poses.Clear();
            animations.Clear();
            for (int i = 0; i < scene.Items.Length; i++)
                if (scene.Items[i].Network != null) indices.Add(i);
        }
        display = visual;
        if (indices.Count == 0 && prefabs == null) return dirty;
        visible.Clear();

        poses.Clear();
        animations.Clear();
        foreach (var entity in objects.Entities)
        {
            if (entity.GetComponent<NetworkPose>() is NetworkPrefab { Tick: >= 0 } prefab) visible.Add(prefab);
            else if (entity.GetComponent<NetworkPose>() is { Tick: >= 0 } pose) poses[pose.SceneId] = pose;
            if (entity.GetComponent<NetworkAnimator>() is { Tick: >= 0 } anim) animations[anim.SceneId] = anim;
        }
        foreach (int index in indices)
        {
            var node = scene.Items[index];
            var settings = node.Network!;
            poses.TryGetValue(node.Id, out var pose);
            animations.TryGetValue(node.Id, out var anim);
            var next = node;
            if ((settings.SyncTransform && pose == null) || (settings.SyncAnimator && anim == null))
                next = node with { Inactive = true };
            else
            {
                if (settings.SyncTransform && pose != null) next = Playback.Pose(node, pose.Transform);
                if (settings.SyncAnimator && anim is { State: 1 })
                    next = next with { Yaw = next.Yaw + anim.Parameters.W * (anim.PlaybackTime % 1) };
            }
            if (visual.Items[index] == next) continue;
            visual.Items[index] = next;
            dirty = true;
        }
        if (visible.Count != 0 || layout.Count != 0)
        {
            dirty |= UpdateInstances(scene.Items.Length);
            display = visual;
        }
        return dirty;
    }

    private bool UpdateInstances(int staticCount)
    {
        bool rebuild = layout.Count != visible.Count;
        for (int i = 0; !rebuild && i < visible.Count; i++)
            rebuild = layout[i] != visible[i].Entity.Id;
        if (rebuild)
        {
            var previous = new HashSet<Guid>(layout);
            layout.Clear();
            int size = staticCount;
            foreach (var instance in visible)
            {
                var id = instance.Entity.Id;
                previous.Remove(id);
                layout.Add(id);
                if (!instances.TryGetValue(id, out var data))
                    instances[id] = data = new Instance(prefabs?.Instantiate(instance) ??
                        throw new InvalidOperationException("Missing project prefab catalogue."));
                size += data.Nodes.Length;
                if (size > 2048) throw new InvalidDataException("网络场景的对象数超出限制。");
            }
            foreach (var id in previous) instances.Remove(id);
            var items = new Node[size];
            Array.Copy(visual.Items, items, staticCount);
            int offset = staticCount;
            foreach (var id in layout)
            {
                instances[id].Nodes.CopyTo(items, offset);
                offset += instances[id].Nodes.Length;
            }
            visual = new Document(items);
        }
        int index = staticCount;
        bool dirty = rebuild;
        foreach (var instance in visible)
        {
            var data = instances[instance.Entity.Id];
            var pose = instance.Transform.LocalMatrix;
            if (pose != data.Pose)
            {
                visual.Items[index] = data.Nodes[0] = Playback.Pose(data.Nodes[0], instance.Transform);
                data.Pose = pose;
                dirty = true;
            }
            index += data.Nodes.Length;
        }
        return dirty;
    }
}
