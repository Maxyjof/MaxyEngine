using System.Numerics;
using Maxy.Networking;
using Maxy.Runtime;
using Sandbox;

using var module = new GameModule();
var root = Directory.CreateTempSubdirectory("Maxy-Prefabs-").FullName;
var dir = Directory.CreateDirectory(Path.Combine(root, "NetworkPrefabs")).FullName;
var path = Path.Combine(dir, "宝箱.prefab");
try
{
    var box = new Node("Chest", "Cube", Scale: 2) { Inactive = true };
    var lid = new Node("Lid", "Sphere", Y: 1) { Parent = box.Id, Parameters = new() { ["Metallic"] = .5f } };
    PrefabSnapshot.Capture(new([box, lid]), box.Id, module).Save(path);
    var types = new NetworkTypes().AddSceneSync();
    NetworkPrefabLibrary.Load(root, module, types);
    using var room = new GameServer(types: types);
    room.EnableSceneVisibility();
    var registry = new NetworkTypes().AddSceneSync();
    var catalogue = NetworkPrefabLibrary.Load(root, module, registry);
    var initial = new Document([new Node("Floor", "Plinth")]);
    var initialVertices = module.Build(initial, null, 0, false).Count;
    var firstDisplay = new NetworkScene(catalogue);
    var lateDisplay = new NetworkScene(catalogue);
    using var first = new GameClient("127.0.0.1", room.Port, types: registry);
    var clients = new List<GameClient> { first };
    void Wait(Func<bool> done, string message)
    {
        for (int i = 0; i < 300 && !done(); i++)
        {
            room.Step();
            foreach (var c in clients) c.Step(default);
            Thread.Sleep(3);
        }
        Check(done(), message);
    }
    Wait(() => first.Connected, "connected using identical local asset catalogues");
    var point = new Vector3(-1.5f, 0, 2.5f);
    var instance = room.SpawnPrefab("宝箱", point, first.Owner);
    var id = instance.Entity.Id;
    Wait(() => first.Objects.Find<NetworkPrefab>(id) != null, "server spawn");
    firstDisplay.Update(initial, first.Objects, out var view);
    Check(view.Items.Length == 3 && view.Items[1].Id == id && view.Items[2].Parent == id &&
        view.Matrix(view.Items[2]).Translation == point + Vector3.UnitY * 2 &&
        module.Build(view, null, 0, false).Count > initialVertices, "nested hierarchy visible in Sandbox geometry");
    Check(!firstDisplay.Update(initial, first.Objects, out _) && first.Objects.OwnerOf(id) == first.Owner,
        "static cache and owner");
    using var late = new GameClient("127.0.0.1", room.Port, types: registry);
    clients.Add(late);
    Wait(() => late.Connected && late.Objects.Find<NetworkPrefab>(id) != null, "late join replay");
    lateDisplay.Update(initial, late.Objects, out var other);
    view.Items[2].Parameters["Metallic"] = .1f;
    Check(view.Items[2].Id == other.Items[2].Id && other.Items[2].Parameters["Metallic"] == .5f,
        "stable child identity and isolated materials");
    instance.VisibilityRange = 1;
    Wait(() => late.Objects.Find<NetworkPrefab>(id) == null, "range exit");
    lateDisplay.Update(initial, late.Objects, out other);
    Check(other.Items.Length == 1 && first.Objects.Find<NetworkPrefab>(id) != null, "whole subtree removed per viewer");
    instance.VisibilityRange = 0;
    Wait(() => late.Objects.Find<NetworkPrefab>(id) != null, "range return");
    instance.Capture(room.Tick, point + Vector3.UnitX, Quaternion.Identity, Vector3.One);
    Wait(() => late.Objects.Find<NetworkPrefab>(id)?.Transform.Position == point + Vector3.UnitX, "interpolated move");
    var sibling = room.SpawnPrefab("宝箱", point + Vector3.UnitZ);
    var siblingId = sibling.Entity.Id;
    Wait(() => late.Objects.Find<NetworkPrefab>(siblingId) != null, "second instance of same asset");
    lateDisplay.Update(initial, late.Objects, out other);
    Check(other.Items.Length == 5 && other.Items[4].Parent == siblingId &&
        other.Items.Select(n => n.Id).Distinct().Count() == 5 &&
        other.Items[1].Translation == point + Vector3.UnitX, "unique ids and original pose survive layout rebuild");
    room.DespawnPrefab(siblingId);
    Wait(() => clients.All(c => c.Objects.Find<NetworkPrefab>(siblingId) == null), "sibling retired independently");
    room.PrefabNodeBudget = 2;
    try { room.SpawnPrefab("宝箱", point); throw new Exception("Exceeded node budget"); }
    catch (InvalidOperationException) { }
    try { first.Objects.Spawn<NetworkPrefab>(); throw new Exception("Client spawn accepted"); }
    catch (InvalidOperationException) { }
    Check(room.DespawnPrefab(id) && !room.DespawnPrefab(id), "despawn and repeated removal");
    Wait(() => clients.All(c => c.Objects.Find<NetworkPrefab>(id) == null), "despawn replicated");
    firstDisplay.Update(initial, first.Objects, out view);
    Check(view.Items.Length == 1 && initial.Items.Length == 1, "original scene restored");

    File.AppendAllText(path, " ");
    var changed = new NetworkTypes().AddSceneSync();
    NetworkPrefabLibrary.Load(root, module, changed);
    using var mismatch = new GameClient("127.0.0.1", room.Port, types: changed);
    clients.Add(mismatch);
    int start = room.Tick;
    while (room.Tick < start + 70)
    {
        room.Step();
        foreach (var c in clients) c.Step(default);
        Thread.Sleep(3);
    }
    Check(!mismatch.Connected && room.PlayerCount == 2, "different catalogue rejected");
    var transient = room.SpawnPrefab("宝箱", point);
    room.ChangeMap("Garden", Guid.NewGuid());
    Check(!transient.IsAttached, "map unload retires dynamic instances");
}
finally
{
    File.Delete(path);
    Directory.Delete(dir);
    Directory.Delete(root);
}

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}
