using System.Numerics;
using CubeRun;
using Maxy.Runtime;

using var module = new GameModule();
var player = new Node("Runner", "Player", X: -4);
var gem = new Node("Stone", "Gem", X: 4, Z: 3, Scale: 2, ScaleY: .5f, ScaleZ: .25f);
var goal = new Node("Portal", "Goal", X: 4, Z: -3, ScaleY: .5f, ScaleZ: 1.5f);
var wall = new Node("Pillar", "Wall", Scale: 2, ScaleY: .75f, ScaleZ: .25f);
var scene = new Document([player, gem, goal, wall]);

foreach (float yaw in new[] { 0f, 90f })
{
    var rotated = new Document([player, gem, goal, wall with { Yaw = yaw }]);
    using var run = (Run)module.Start(rotated);
    for (int i = 0; i < 80; i++) run.Step(Vector2.UnitX);
    float halfWidth = .57f * (yaw == 0 ? 2f : .5f);
    if (Math.Abs(run.Position.X + halfWidth + .36f) > .06f) throw new Exception($"Jolt wall mismatch at {yaw}°");

    var frame = module.Build(rotated, run, 1, false);
    var selected = Enumerable.Range(0, rotated.Items.Length).SelectMany(i => module.WorldVertices(rotated, run, 1, i)).ToArray();
    if (!frame.TakeLast(selected.Length).SequenceEqual(selected)) throw new Exception("Object selection differs from rendered geometry");
    var pillar = module.WorldVertices(rotated, run, 1, 3);
    if (Math.Abs(pillar.Max(v => v.Position.X) - halfWidth) > .001f ||
        Math.Abs(pillar.Max(v => v.Position.Y) - 2.05f * 1.5f) > .001f)
        throw new Exception("Pillar scale mismatch");
}

using (var run = (Run)module.Start(scene))
{
    var swapped = new Document([player, gem, goal, wall with { Scale = .5f, ScaleZ = 4, ScaleY = 2 }]);
    Playback.ApplyEdit(module, run, scene, swapped);
    for (int i = 0; i < 80; i++) run.Step(Vector2.UnitX);
    if (Math.Abs(run.Position.X + .645f) > .06f) throw new Exception("Live collider scale ignored");
}

foreach (float yaw in new[] { 0f, 90f })
{
    var pickup = new Document([player, gem with { X = -2, Z = 0, Yaw = yaw }, goal]);
    using var run = (Run)module.Start(pickup);
    for (int i = 0; i < 14; i++) run.Step(Vector2.UnitX);
    bool hidden = module.WorldVertices(pickup, run, 0, 1).Length == 0;
    if (hidden != (yaw == 0) || hidden != run.Collected.Contains(gem.Id))
        throw new Exception("Rotated pickup geometry mismatch");
}
foreach (var invalid in new[] { player with { ScaleZ = 2 }, wall with { ScaleY = 2 }, gem with { Y = .1f } })
{
    try
    {
        module.Validate(new Document(scene.Items.Select(n => n.Id == invalid.Id ? invalid : n).ToArray()));
        throw new Exception("Invalid gameplay transform accepted");
    }
    catch (InvalidDataException) { }
}
Console.WriteLine("PASS Cube Run: nonuniform scaling, rotated Jolt walls, live updates, pickup and selection meshes");
