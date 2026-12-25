using System.Numerics;
using Maxy.Rendering;
using Maxy.Runtime;

using var module = new Example();
var catalog = Playback.Catalog(module);
if (catalog["Drift"]["Speed"] != 2 || catalog["Bob"]["Amplitude"] != .25f ||
    !catalog.ContainsKey("Spin") || !catalog.ContainsKey("Pulse") || catalog["Drift"].Count != 1)
    throw new Exception("Inspector metadata");
var root = new Node("Origin", "Point", X: 10);
var child = new Node("Child", "Point", Y: 2, Pitch: 14, Yaw: -25, Roll: 39, Scale: 1.2f, ScaleZ: .5f)
{
    Parent = root.Id,
    Components = new()
    {
        ["Bob"] = new() { ["Amplitude"] = .5f, ["Speed"] = MathF.PI / 2 },
        ["Drift"] = new() { ["Speed"] = 3 },
        ["Spin"] = new() { ["Speed"] = 90 },
        ["Pulse"] = new() { ["Speed"] = MathF.PI / 2, ["Amplitude"] = .25f }
    }
};
var scene = new Document([child, root]);
for (int iteration = 0; iteration < 2; iteration++)
{
    using var run = Playback.Start(module, scene);
    for (int i = 0; i < 60; i++) run.Step(Vector2.Zero);
    Playback.Build(module, scene, run, 1);
    if (module.Last != module.Play || module.Play.Steps != 60) throw new Exception("Inner session");
    var frame = module.Seen!;
    if (Vector3.Distance(frame.Matrix(frame.Items[0]).Translation, new(13, 2.5f, 0)) > .001f ||
        MathF.Abs(frame.Items[0].Scaling.Z - .75f) > .001f ||
        MathF.Abs(Quaternion.Dot(frame.Items[0].Rotation, (child with { Yaw = 65 }).Rotation)) < .99999f)
        throw new Exception("Component composition");
    frame.Items[0].Components["Drift"]["Speed"] = 0;
    if (scene.Items[0] != child || child.X != 0 || child.Components["Drift"]["Speed"] != 3)
        throw new Exception("Play edited the source");
}
if (module.Disposals != 2 || Drift.Removed != 2) throw new Exception("Component cleanup");
foreach (var pitch in new[] { -90f, -60f, 90f, 110f })
{
    var item = child with { Parent = null, Pitch = pitch, Components = new() { ["Drift"] = new() } };
    var rotations = new Document([item]);
    using var run = Playback.Start(module, rotations);
    run.Step(Vector2.Zero);
    Playback.Build(module, rotations, run, 1);
    if (MathF.Abs(Quaternion.Dot(module.Seen!.Items[0].Rotation, item.Rotation)) < .99999f)
        throw new Exception("Rotation conversion");
}
foreach (var argsToReject in new Dictionary<string, Dictionary<string, float>>[] {
    new() { ["Unknown"] = new() }, new() { ["Spin"] = new() { ["Typo"] = 1 } },
    new() { ["Spin"] = new() { ["Speed"] = float.NaN } } })
{
    try
    {
        using var run = Playback.Start(module, new Document([root with { Components = argsToReject }]));
        throw new Exception("Invalid component accepted");
    }
    catch (InvalidDataException) { }
}
Console.WriteLine("PASS inspector, project components, transform composition, play isolation, restart, cleanup, invalid data");

public sealed class Drift : Behaviour
{
    public float Speed { get; set; } = 2;
    public float Computed => Speed * 2;
    public static int Removed;
    public override void Update(float deltaSeconds) => Transform.Position += Vector3.UnitX * Speed * deltaSeconds;
    public override void OnDestroy() => Removed++;
}

sealed class Example : IGameModule
{
    public Prefab[] Prefabs { get; } = [new("Point", "Point", 1, 1)];
    public string[] Scripts => [];
    public int Disposals;
    public Document? Seen;
    public IPlaySession? Last;
    public Session Play = null!;
    public void Validate(Document scene) => scene.Validate();
    public IPlaySession Start(Document scene) => Play = new Session(this);
    public List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview)
    {
        Seen = scene;
        Last = game;
        return [];
    }
    public void Dispose() { }

    public sealed class Session(Example host) : IPlaySession
    {
        public int Steps;
        public string Hint => "";
        public string Hud => "";
        public string? Result => null;
        public void Step(Vector2 input) => Steps++;
        public void Dispose() => host.Disposals++;
    }
}
