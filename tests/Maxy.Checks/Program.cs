using CubeRun;
using Maxy.Physics3D;
using System.Numerics;

var scene = Scene.Load(Path.Combine(AppContext.BaseDirectory, "Main.scene"));
using var physics = new PhysicsHost();
for (int iteration = 0; iteration < 20; iteration++)
{
    using var run = new Run(physics, scene);
    void Go(float x, float z)
    {
        for (int i = 0; i < 300; i++)
        {
            var d = new Vector2(x, z) - run.Position;
            if (run.Won || d.Length() < .06f) return;
            run.Advance(Vector2.Normalize(d));
        }
        throw new Exception($"Blocked at {run.Position} on way to {x},{z}");
    }
    Go(-5, 4); Go(5, 4); Go(5, 3);
    if (run.Won || run.Collected.Count != 0) throw new Exception("Early exit");
    Go(5, 4); Go(-5, 4); Go(-5, -3); Go(0, -3); Go(0, 2);
    Go(0, -3); Go(4, -3); Go(5, -3); Go(5, 3);
    if (!run.Won) throw new Exception("Exit failed");
}
using var collision = new Run(physics, scene);
for (int i = 0; i < 36; i++) collision.Advance(-Vector2.UnitY);
for (int i = 0; i < 120; i++) collision.Advance(Vector2.UnitX);
if (collision.Position.X is > -3.35f or < -3.55f) throw new Exception("Collision failed");
Console.WriteLine($"PASS 20 restarts / locked exit / victory / Jolt collision at {collision.Position}");

string file = Path.Combine(Path.GetTempPath(), $"maxy-{Guid.NewGuid():N}.scene");
try
{
    var changed = scene with { Speed = 7 };
    changed.Save(file);
    var loaded = Scene.Load(file);
    if (loaded.Speed != 7 || !loaded.Items.SequenceEqual(scene.Items)) throw new Exception("Scene roundtrip");
    var items = loaded.Items.ToArray();
    items[0] = items[0] with { X = items[1].X, Z = items[1].Z };
    try { (loaded with { Items = items }).Save(file); throw new Exception("Overlap accepted"); }
    catch (InvalidDataException) { }
    if (!Scene.Load(file).Items.SequenceEqual(scene.Items)) throw new Exception("Invalid save overwrote file");
    Console.WriteLine("PASS scene save / reload / reject overlap");
}
finally { File.Delete(file); }

var withExtra = scene with { Items = [.. scene.Items, new Item("Extra", "Gem", 2, -4, Script: "Spin")] };
using (var extra = new Run(physics, withExtra))
{
    extra.Advance(Vector2.Zero);
    if (withExtra.Total != 4 || extra.Scripts.Count != 4 || extra.Scripts[withExtra.Items[^1]].Angle <= 0)
        throw new Exception("Script binding or gem count failed");
}
var enlarged = scene with { Items = scene.Items.Select(i => i.Name == "Pillar 01" ? i with { Scale = 1.5f, Yaw = 45 } : i).ToArray() };
using (var hit = new Run(physics, enlarged))
{
    for (int i = 0; i < 36; i++) hit.Advance(-Vector2.UnitY);
    for (int i = 0; i < 80; i++) hit.Advance(Vector2.UnitX);
    if (hit.Position.X > -3.8f) throw new Exception("Transformed collider mismatch");
}
Console.WriteLine("PASS script catalog / variable gem count / rotated scaled obstacle");
