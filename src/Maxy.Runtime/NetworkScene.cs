using Maxy.Networking;

namespace Maxy.Runtime;

/// <summary>Resolve client channel replicas to scene-local transforms, preserving authored parenting and inactive flags.</summary>
public sealed class NetworkScene
{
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
            poses.Clear();
            animations.Clear();
            for (int i = 0; i < scene.Items.Length; i++)
                if (scene.Items[i].Network != null) indices.Add(i);
        }
        display = visual;
        if (indices.Count == 0) return dirty;

        poses.Clear();
        animations.Clear();
        foreach (var entity in objects.Entities)
        {
            if (entity.GetComponent<NetworkPose>() is { Tick: >= 0 } pose) poses[pose.SceneId] = pose;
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
        return dirty;
    }
}
