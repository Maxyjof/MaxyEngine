using System.Numerics;
using Maxy.Rendering;
using Maxy.Runtime;

using var game = new TestModule();
var external = new Node("外部父级", "Box", X: 5);
var root = new Node("组", "Box", X: 2, Yaw: 30, Scale: 2) { Parent = external.Id };
var child = new Node("子对象", "Box", Y: 7)
{
    Parent = root.Id,
    Components = new() { ["Move"] = new() { ["Speed"] = 2 } },
    DisabledComponents = ["Move"], Parameters = new() { ["Test"] = 9 }
};
var leaf = new Node("叶子", "Box") { Parent = child.Id };
Document original = new([leaf, child, external, root]);
var prefab = PrefabSnapshot.Capture(original, root.Id, game);
child.Components["Move"]["Speed"] = 0;
var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".prefab");
try
{
    prefab.Save(path);
    var loaded = PrefabSnapshot.Load(path, game);
    var first = loaded.Instantiate(original, game, Vector3.UnitX);
    var second = loaded.Instantiate(first, game);
    if (original.Items.Length != 4 || first.Items.Length != 7 || second.Items.Length != 10 ||
        second.Items.Select(n => n.Id).Distinct().Count() != 10) throw new Exception("IDs");
    var nodes = second.Items;
    if (nodes[4].Parent != null || nodes[4].X != 3 || nodes[4].Yaw != 30 || nodes[4].Scale != 2 ||
        nodes[5].Parent != nodes[4].Id || nodes[6].Parent != nodes[5].Id || nodes[8].Parent != nodes[7].Id)
        throw new Exception("Hierarchy");
    nodes[5].Parameters.Clear();
    nodes[5].Components["Move"].Clear();
    nodes[5].DisabledComponents.Clear();
    if (nodes[8].Parameters["Test"] != 9 || nodes[8].Components["Move"]["Speed"] != 2 ||
        !nodes[8].DisabledComponents.Contains("Move")) throw new Exception("Copy isolation");

    void Reject(Document invalid)
    {
        invalid.Save(path);
        try { PrefabSnapshot.Load(path, game); throw new Exception("Invalid snapshot accepted"); }
        catch (InvalidDataException) { }
    }
    Reject(new([]));
    Reject(new([external, root with { Parent = null }]));
    Reject(new([new("坏类型", "Unknown")]));
    Reject(new([new("坏组件", "Box") { Components = new() { ["Missing"] = new() } }]));
    var unique = new Node("单例", "Singleton");
    Document scene = new([unique]);
    var singleton = PrefabSnapshot.Capture(scene, unique.Id, game);
    try { singleton.Instantiate(scene, game); throw new Exception("Duplicate accepted"); }
    catch (InvalidDataException) { }
    Console.WriteLine("PASS prefab roundtrip, local TRS, ID remap, component isolation, invalid and unique rejection");
}
finally { File.Delete(path); }

sealed class TestModule : IGameModule, IBehaviourProvider
{
    public Prefab[] Prefabs => [new("Box", "盒子", 1, 1), new("Singleton", "单例", 1, 1, Unique: true)];
    public string[] Scripts => [];
    public void Register(BehaviourRegistry registry) =>
        registry.Add("Move", "移动", () => new Move(), new BehaviourField<Move>("Speed", "速度", "", 0, (m, v) => m.Speed = v));
    public void Validate(Document scene) => scene.Validate();
    public IPlaySession Start(Document scene) => throw new NotSupportedException();
    public List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview) => throw new NotSupportedException();
    public void Dispose() { }
}

sealed class Move : Behaviour { public float Speed { get; set; } }
