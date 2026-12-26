using Maxy.Physics3D;
using Maxy.Rendering;
using Maxy.Runtime;

namespace CubeRun;

public sealed class GameModule : IGameModule, ISceneGeometry
{
    private readonly Island island = new();
    private readonly Island thumbnail = new(empty: true);
    private PhysicsHost? physics;
    internal static readonly ObjectField PlayerSpeed = new("玩家控制", "MoveSpeed", "移动速度", 5, 1, 12, "m/s", "Speed");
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

    public void Dispose()
    {
        physics?.Dispose();
        physics = null;
    }
}
