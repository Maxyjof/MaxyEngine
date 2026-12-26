#if PROJECT_HOST
using System.Numerics;
using Maxy.Networking;
using Maxy.Physics3D;
using Maxy.Runtime;

namespace Maxy.Server;

/// <summary>Owns the simulation for scene-authored channels. Project code only runs on the server.</summary>
internal sealed class NetworkSceneHost : IDisposable
{
    private readonly IGameModule module;
    private readonly List<Binding> bindings = [];
    private Document? source;
    private IPlaySession? scripts;
    private PhysicsHost? host;
    private RigidSimulation? physics;
    private int startTick;

    private sealed record Binding(int Index, SceneReplica Replica, Vector3 Center);

    public NetworkSceneHost(IGameModule module, GameServer server)
    {
        this.module = module;
        server.EnableSceneVisibility();
    }

    public void Step(GameServer server, Document scene)
    {
        if (!ReferenceEquals(source, scene)) Load(server, scene);
        if (bindings.Count == 0) return;
        scripts?.Step(default);
        physics?.Step();
        var live = Playback.VisualState(scene, scripts).Scene;
        foreach (var (index, replica, center) in bindings)
        {
            var node = live.Items[index];
            var config = node.Network!;
            if (config.OwnerNumber != 0)
            {
                Guid owner = Guid.Empty;
                foreach (var player in server.Players)
                    if (player.Number == config.OwnerNumber) { owner = player.Id; break; }
                if (owner != server.Objects.OwnerOf(replica.Entity.Id))
                    server.TransferOwnership(replica.Entity.Id, owner);
            }
            if (config.VisibilityRange > 0)
                replica.VisibilityPosition = live.Matrix(node).Translation;

            switch (replica)
            {
                case NetworkRigidbody rigid:
                    var state = physics!.Read(node.Id);
                    var origin = state.Position - Vector3.Transform(center, state.Rotation);
                    rigid.Capture(server.Tick, origin, state.Rotation, scene.Items[index].Scaling,
                        state.Velocity, state.AngularVelocity);
                    rigid.VisibilityPosition = state.Position;
                    break;
                case NetworkTransform pose:
                    pose.Capture(server.Tick, node.Translation, node.Rotation, node.Scaling);
                    break;
                case NetworkAnimator animator:
                    // Sandbox state 1 is a six-second turntable. Projects can author other clips via the same API.
                    const float speed = 1f / 6;
                    animator.Capture(server.Tick, 1, (server.Tick - startTick) * speed / Motor.TickRate,
                        speed, new Vector4(0, 1, 0, 360));
                    break;
            }
        }
    }

    private void Load(GameServer server, Document scene)
    {
        Clear();
        source = scene;
        server.PrefabNodeBudget = 2048 - scene.Items.Length;
        startTick = server.Tick;
        var inactive = scene.InactiveIds();
        for (int i = 0; i < scene.Items.Length; i++)
        {
            var node = scene.Items[i];
            if (node.Network is not { } config || inactive.Contains(node.Id)) continue;
            if (!module.CanNetwork(scene, node)) throw new InvalidDataException($"{node.Name} 不支持网络同步。");

            void Bind(SceneReplica channel, Vector3 center = default)
            {
                channel.SceneId = node.Id;
                channel.SyncRate = config.SyncRate;
                channel.VisibilityRange = config.VisibilityRange;
                bindings.Add(new(i, channel, center));
            }

            if (config.SyncRigidbody)
                Bind(server.Objects.Spawn<NetworkRigidbody>(), AddBody(node));
            else if (config.SyncTransform)
                Bind(server.Objects.Spawn<NetworkTransform>());
            if (config.SyncAnimator)
                Bind(server.Objects.Spawn<NetworkAnimator>());
        }

        // Do not run unrelated single-player scripts on the server.
        if (bindings.Count != 0 && scene.Items.Any(n => n.Network is { SyncTransform:true, SyncRigidbody:false } && n.Components.Count != 0))
        {
            var scriptScene = new Document(scene.Items.Select(n => n.Network is { SyncTransform:true, SyncRigidbody:false }
                ? n : n with { Components = [], DisabledComponents = [], TypedComponents = [] }).ToArray());
            scripts = Playback.Start(module, scriptScene);
        }
    }

    private Vector3 AddBody(Node node)
    {
        if (physics == null)
        {
            host ??= new PhysicsHost();
            physics = host.CreateSimulation();
            physics.AddBox(Guid.Empty, new(0, -.5f, 0), Quaternion.Identity, new(1000, .5f, 1000), false);
        }
        // Sandbox meshes use a floor pivot. Derive an oriented box from the scaled model in local space.
        var local = node with { X = 0, Y = 0, Z = 0, Yaw = 0, Roll = 0, Pitch = 0 };
        var vertices = ((ISceneGeometry)module).WorldVertices(new Document([local]), null, 0, 0);
        if (vertices.Length == 0) throw new InvalidDataException($"{node.Name} 缺少刚体几何。");
        Vector3 min = vertices[0].Position, max = min;
        foreach (var vertex in vertices)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }
        var center = (min + max) * .5f;
        var half = Vector3.Max(new Vector3(.0001f), (max - min) * .5f);
        physics.AddBox(node.Id, node.Translation + Vector3.Transform(center, node.Rotation), node.Rotation, half);
        return center;
    }

    private void Clear()
    {
        foreach (var binding in bindings)
            if (binding.Replica.IsAttached) binding.Replica.Entity.Destroy();
        bindings.Clear();
        physics?.Dispose();
        physics = null;
        scripts?.Dispose();
        scripts = null;
    }

    public void Dispose()
    {
        try { Clear(); }
        finally { host?.Dispose(); }
    }
}
#endif
