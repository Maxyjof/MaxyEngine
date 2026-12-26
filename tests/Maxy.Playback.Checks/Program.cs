using System.Numerics;
using Maxy;
using Maxy.Rendering;
using Maxy.Runtime;

using var module = new Example();
var catalog = Playback.Catalog(module);
if (catalog["Drift"]["Speed"] != 2 || catalog["Bob"]["Amplitude"] != .25f ||
    !catalog.ContainsKey("Spin") || !catalog.ContainsKey("Pulse") || catalog["Drift"].Count != 1)
    throw new Exception("Inspector metadata");
if (Playback.Title(module, "Bob") != "浮动" || Playback.Title(module, "Spin", "Speed") != "转速"
    || Playback.Unit(module, "Bob", "Amplitude") != "m" || Playback.Unit(module, "Spin", "Speed") != "°/s"
    || Playback.Title(module, "Missing") != "Missing" || Playback.Title(module, "Drift", "Speed") != "Speed"
    || Playback.Unit(module, "Drift", "Speed") != "")
    throw new Exception("Reflection label metadata");
catalog["Drift"]["Speed"] = 99;
if (Playback.Catalog(module)["Drift"]["Speed"] != 2 || Drift.Created != 1)
    throw new Exception("Uncached inspector or leaked mutable default values");
if (typeof(Behaviour).Assembly.GetExportedTypes().Any(t => t.IsSubclassOf(typeof(Behaviour))))
    throw new Exception("Project behaviours leaked into runtime");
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

using var manual = new ExplicitModule();
var registered = Playback.Catalog(manual);
if (registered.Count != 1 || registered["Move"]["Rate"] != 4 ||
    Playback.Title(manual, "Move") != "行进" || Playback.Title(manual, "Move", "Rate") != "速度" ||
    Playback.Unit(manual, "Move", "Rate") != "m/s")
    throw new Exception("Explicit catalog or metadata failure");
var moving = root with
{
    Components = new() { ["Move"] = new() },
    Parameters = new() { ["Factor"] = 2 }
};
var disabled = moving with { DisabledComponents = ["Move"] };
var disabledScene = new Document([disabled]);
var constructors = Drift.Created;
for (var i = 0; i < 10; i++)
{
    Playback.ValidateComponents(manual, disabledScene);
    _ = Playback.Catalog(manual);
}
if (manual.Registrations != 1 || Drift.Created != constructors)
    throw new Exception("Explicit registration unexpectedly used component constructors");
int beforeStart = Drift.StartedCount;
int beforeDestroy = Drift.Removed;
using (var paused = Playback.Start(manual, disabledScene))
{
    paused.Step(Vector2.Zero);
    Playback.Build(manual, disabledScene, paused, 1);
    var snapshot = manual.Seen!.Items[0];
    if (Drift.StartedCount != beforeStart || snapshot.X != disabled.X)
        throw new Exception("Disabled component must skip Start and Update");
    snapshot.Parameters.Clear();
    snapshot.DisabledComponents.Clear();
    if (disabled.Parameters["Factor"] != 2 || !disabled.DisabledComponents.Contains("Move"))
        throw new Exception("Session-owned dictionaries mutated authored scene");
}
if (Drift.Removed != beforeDestroy + 1)
    throw new Exception("OnDestroy missing for disabled component");

var activeScene = new Document([moving]);
using (var active = Playback.Start(manual, activeScene))
{
    active.Step(Vector2.Zero);
    Playback.Build(manual, activeScene, active, 1);
    if (Drift.StartedCount != beforeStart + 1 || MathF.Abs(manual.Seen!.Items[0].X - 10 - 4f / 60) > .0001f)
        throw new Exception("Explicit default setter failed");
}

using (var active = Playback.Start(manual, activeScene))
{
    var initialStarts = Drift.StartedCount;
    for (int i = 0; i < 15; i++) active.Step(Vector2.Zero);
    Node Render(Document d)
    {
        Playback.Build(manual, d, active, 0);
        return manual.Seen!.Items[0];
    }
    var changed = new Document([moving with { Z = 5, Components = new() { ["Move"] = new() { ["Rate"] = 8 } } }]);
    Playback.ApplyEdit(manual, active, activeScene, changed);
    if (Vector3.Distance(Render(changed).Translation, new(11, 0, 5)) > .001f)
        throw new Exception("Paused edit not reflected or lost accumulated drift");
    for (int i = 0; i < 15; i++) active.Step(Vector2.Zero);
    var stopped = new Document([changed.Items[0] with { DisabledComponents = ["Move"] }]);
    Playback.ApplyEdit(manual, active, changed, stopped);
    active.Step(Vector2.Zero);
    if (Math.Abs(Render(stopped).X - 13) > .001f) throw new Exception("Live speed or disable failed");
    Playback.ApplyEdit(manual, active, stopped, activeScene);
    active.Step(Vector2.Zero);
    if (Drift.StartedCount != initialStarts + 1 || Math.Abs(Render(activeScene).X - (13 + 4f / 60)) > .001f)
        throw new Exception("Re-enable restarted component or failed to restore default");
    try
    {
        Playback.ApplyEdit(manual, active, activeScene, new Document([root]));
        throw new Exception("Removed script during play");
    }
    catch (InvalidOperationException) { }
    var invalid = new Document([moving with { X = 100, Components = new() { ["Move"] = new() { ["Rate"] = float.NaN } } }]);
    try { Playback.ApplyEdit(manual, active, activeScene, invalid); throw new Exception("Nonfinite edit accepted"); }
    catch (InvalidDataException) { }
    if (Render(activeScene).X > 14 || moving.X != 10 || moving.Components["Move"].Count != 0)
        throw new Exception("Source mutated or invalid edit leaked");
}
Console.WriteLine("PASS live transforms, fields, defaults, pause, re-enable, edit isolation and lifecycle");

try
{
    Playback.ValidateComponents(manual, scene);
    throw new Exception("Explicit registration should replace reflection scanning");
}
catch (InvalidDataException) { }
Console.WriteLine("PASS project-only reflection, inspector cache, explicit registration, lifecycle and isolated dictionaries");

var diagnosticNode = root with { Components = new() { [nameof(DiagnosticExample)] = new() } };
var diagnosticScene = new Document([diagnosticNode]);
List<ScriptLog> firstLogs = [], secondLogs = [];
using (var first = Playback.Start(module, diagnosticScene, firstLogs.Add))
{
    using (var second = Playback.Start(module, diagnosticScene, secondLogs.Add))
    {
        second.Step(default);
        if (firstLogs.Count != 0 || secondLogs.Count != 4 ||
            secondLogs[0] is not { Level: ScriptLogLevel.Info, Message: "开始", Detail: "" } ||
            secondLogs[1].Level != ScriptLogLevel.Warning || secondLogs[2].Level != ScriptLogLevel.Error ||
            secondLogs[3] is not { Level: ScriptLogLevel.Error, Message: "命令失败" } ||
            !secondLogs[3].Detail.Contains("参数无效") || !secondLogs[3].Detail.Contains(nameof(InvalidOperationException)))
            throw new Exception("Script log levels, exception text or isolation");
        if (secondLogs.Any(e => e.EntityId != root.Id || e.EntityName != root.Name ||
            e.Component != nameof(DiagnosticExample) || Path.GetFileName(e.File) != "DiagnosticExample.cs" ||
            e.Member != "Start" || e.Line <= 0) || secondLogs.Select(e => e.Line).Distinct().Count() != 4)
            throw new Exception("Script log entity or source metadata");
    }
    if (secondLogs.Count != 5 || secondLogs[^1] is not { Member: "OnDestroy", Message: "停止" })
        throw new Exception("Teardown logs");
    first.Step(default);
    first.Step(default);
    if (firstLogs.Count != 5 || firstLogs[^1].Component != "DynamicScript" || secondLogs.Count != 5)
        throw new Exception("Dynamic script or cross-session leakage");
}
using (var silent = Playback.Start(module, diagnosticScene)) silent.Step(default);
if (firstLogs.Count != 6 || secondLogs.Count != 5) throw new Exception("Headless listener leakage");
Console.WriteLine("PASS component log levels, caller metadata, dynamic scripts, teardown and isolated sinks");

public sealed class Drift : Behaviour
{
    public float Speed { get; set; } = 2;
    public float Computed => Speed * 2;
    public static int Created;
    public static int Removed;
    public static int StartedCount;
    public Drift() => Created++;
    public override void Start() => StartedCount++;
    public override void Update(float deltaSeconds) => Transform.Position += Vector3.UnitX * Speed * deltaSeconds;
    public override void OnDestroy() => Removed++;
}

class Example : IGameModule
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

sealed class ExplicitModule : Example, IBehaviourProvider
{
    public int Registrations;
    public void Register(BehaviourRegistry registry)
    {
        Registrations++;
        registry.Add("Move", "行进", static () => new Drift(),
            new BehaviourField<Drift>("Rate", "速度", "m/s", 4f, static (c, v) => c.Speed = v));
    }
}
