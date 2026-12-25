using CubeRun;
using Maxy.Runtime;

using System.Numerics;

var scene = Document.Load(Path.Combine(AppContext.BaseDirectory, "Main.scene"));
using (IGameModule module = new GameModule())
{
    module.Validate(scene);

    for (int iteration = 0; iteration < 20; iteration++)
    {
        using var run = (Run)module.Start(scene);
        void Go(float x, float z)
        {
            for (int i = 0; i < 300; i++)
            {
                var d = new Vector2(x, z) - run.Position;
                if (run.Won || d.Length() < .06f) return;
                run.Step(Vector2.Normalize(d));
            }
            throw new Exception($"Blocked at {run.Position} on way to {x},{z}");
        }
        Go(-5, 4); Go(5, 4); Go(5, 3);
        if (run.Won || run.Collected.Count != 0) throw new Exception("Early exit");
        Go(5, 4); Go(-5, 4); Go(-5, -3); Go(0, -3); Go(0, 2);
        Go(0, -3); Go(4, -3); Go(5, -3); Go(5, 3);
        if (!run.Won) throw new Exception("Exit failed");
    }
    using var collision = (Run)module.Start(scene);
    for (int i = 0; i < 36; i++) collision.Step(-Vector2.UnitY);
    for (int i = 0; i < 120; i++) collision.Step(Vector2.UnitX);
    if (collision.Position.X is > -3.35f or < -3.55f) throw new Exception("Collision failed");
    Console.WriteLine($"PASS 20 restarts / locked exit / victory / Jolt collision at {collision.Position}");

    string file = Path.Combine(Path.GetTempPath(), $"maxy-{Guid.NewGuid():N}.scene");
    try
    {
        var changed = scene with { Speed = 7 };
        changed.Save(file);
        var loaded = Document.Load(file);
        if (loaded.Speed != 7 || !SameScene(loaded, scene)) throw new Exception("Scene roundtrip");
        var items = loaded.Items.ToArray();
        items[0] = items[0] with { X = items[1].X, Z = items[1].Z };
        try { var invalid = loaded with { Items = items }; module.Validate(invalid); invalid.Save(file); throw new Exception("Overlap accepted"); }
        catch (InvalidDataException) { }
        if (!SameScene(Document.Load(file), scene)) throw new Exception("Invalid save overwrote file");
        Console.WriteLine("PASS scene save / reload / reject overlap");
    }
    finally { File.Delete(file); }

    var withExtra = scene with { Items = [.. scene.Items, new Node("Extra", "Gem", 2, -4, Script: "Spin")] };
    using (var extra = (Run)module.Start(withExtra))
    {
        extra.Step(Vector2.Zero);
        if (withExtra.Items.Count(i => i.Kind == "Gem") != 4 || extra.Scripts.Count != 4 || extra.Scripts[withExtra.Items[^1].Id].Angle <= 0)
            throw new Exception("Script binding or gem count failed");
    }
    var enlarged = scene with { Items = scene.Items.Select(i => i.Name == "Pillar 01" ? i with { Scale = 1.5f, Yaw = 45 } : i).ToArray() };
    using (var hit = (Run)module.Start(enlarged))
    {
        for (int i = 0; i < 36; i++) hit.Step(-Vector2.UnitY);
        for (int i = 0; i < 80; i++) hit.Step(Vector2.UnitX);
        if (hit.Position.X > -3.8f) throw new Exception("Transformed collider mismatch");
    }
    Console.WriteLine("PASS script catalog / variable gem count / rotated scaled obstacle");

    foreach (var prefab in module.Prefabs)
    {
        var preview = new Document([new Node(prefab.Kind, prefab.Kind)]);
        var mesh = module.Build(preview, null, 0, true);
        if (mesh.Count == 0 || mesh.Count % 3 != 0) throw new Exception($"No preview for {prefab.Kind}");
    }
    var parent = new Node("Parent", "Cube", 1, -2, Yaw: 32, Scale: .7f, Roll: 17, ScaleZ: 2);
    var child = new Node("Child", "Cube", 2, 1, Y: .3f, Pitch: 20, ScaleY: .8f) { Parent = parent.Id };
    var linked = scene with { Items = [.. scene.Items, child, parent] };
    using var session = module.Start(linked);
    var edit = module.Build(linked, null, 0, false).ToArray();
    var play = module.Build(linked, session, 0, false);
    if (edit.Length != play.Count) throw new Exception("Editor/player triangle count mismatch");
    for (int i = 0; i < edit.Length; i++)
        if (Vector3.Distance(edit[i].Position, play[i].Position) > .0001f)
            throw new Exception($"Editor/player transform mismatch at vertex {i}");
    Console.WriteLine($"PASS prefab previews / nested transforms / {play.Count / 3} triangles");
}
for (int i = 0; i < 3; i++)
{
    using IGameModule reloaded = new GameModule();
    using var session = reloaded.Start(scene);
    session.Step(Vector2.UnitX);
    if (session.Result != null || !session.Hud.Contains("0 / 3")) throw new Exception("Reloaded session invalid");
}
Console.WriteLine("PASS dispose and reopen Cube Run module");

static bool SameScene(Document left, Document right) =>
    System.Text.Json.JsonSerializer.Serialize(left.Items) == System.Text.Json.JsonSerializer.Serialize(right.Items);
