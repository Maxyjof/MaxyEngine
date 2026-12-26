using System.Numerics;
using Maxy.Physics3D;
using Maxy.Rendering;
using Maxy.Runtime;

namespace CubeRun;

public sealed class GameModule : IGameModule, ISceneGeometry, IColliderGizmos, IGizmoPose
{
    private readonly Island island = new();
    private readonly Island thumbnail = new(empty: true);
    private PhysicsHost? physics;
    internal static readonly ObjectField PlayerSpeed = new("玩家控制", "MoveSpeed", "移动速度", 5, 1, 12, "m/s", "Speed") { Tooltip = "控制玩家每秒移动的距离。" };
    public ObjectField[] Fields(Document scene, Node node) => node.Kind == "Player" ? [PlayerSpeed] : [];

    public Prefab[] Prefabs { get; } =
    [
        new("Gem", "晶体", 1f, 2.05f, Grounded: true, Tint: "FFBE5A"),
        new("Wall", "遗迹柱", .9f, 2.7f, Grounded: true, Scriptable: false),
        new("Pine", "雪松", 1.25f, 3.45f, Tint: "69D4A5"),
        new("Rock", "岩石", .38f, 2.1f),
        new("Cube", "方块", .5f, 1.95f),
        new("Player", "玩家", .38f, 1.5f, Tint: "7CCCFB", Unique: true, Grounded: true, FixedSize: true, Scriptable: false),
        new("Goal", "传送门", 1.1f, 3.2f, Tint: "C29AFC", Unique: true, Grounded: true, Scriptable: false)
    ];
    public string[] Scripts { get; } = ScriptCatalog.Names.ToArray();

    public void Validate(Document scene) => CubeRules.Validate(scene);
    public IPlaySession Start(Document scene) => new Run(physics ??= new PhysicsHost(), scene);
    public List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview) =>
        (preview ? thumbnail : island).Build(scene, (Run?)game, time);

    public Vertex[] WorldVertices(Document scene, IPlaySession? game, float time, int index) =>
        thumbnail.Build(scene, (Run?)game, time, index).ToArray();

    public Matrix4x4 GizmoMatrix(Document scene, IPlaySession? game, Node node) =>
        game is Run run ? run.Matrix(node) : scene.Matrix(node);

    public void DrawColliders(Document scene, IPlaySession? game, Gizmos gizmos)
    {
        // Match BoardPhysics. Trigger ellipses show the region swept by the player's centre.
        var run = game as Run;
        foreach (var node in scene.Items)
        {
            if (node.Kind == "Wall")
                gizmos.Box(new(node.X, .87f * node.Scaling.Y, node.Z),
                    new Vector3(1.14f, 1.74f, 1.14f) * node.Scaling, node.Rotation);
            if (node.Kind == "Player")
            {
                var p = run?.Position ?? node.Position;
                gizmos.Box(new(p.X, .36f, p.Y), new(.72f));
            }
        }
        foreach (int side in new[] { -1, 1 })
        {
            gizmos.Box(new(side * 7.5f, .36f, 0), new(1, .72f, 12));
            gizmos.Box(new(0, .36f, side * 5.5f), new(16, .72f, 1));
        }
        gizmos.Color = 0xFFCC6E;
        foreach (var node in scene.Items)
        {
            if (node.Kind is not ("Gem" or "Goal") || run?.Collected.Contains(node.Id) == true) continue;
            Vector3 Point(int i)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / 32);
                var local = new Vector3(cos * (.36f + .34f * node.Scaling.X), .03f, sin * (.36f + .34f * node.Scaling.Z));
                return node.Translation + Vector3.Transform(local, node.Rotation);
            }
            for (int i = 0; i < 32; i++) gizmos.Line(Point(i), Point(i + 1));
        }
    }

    public void Dispose()
    {
        physics?.Dispose();
        physics = null;
    }
}
