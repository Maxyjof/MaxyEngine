using System.Numerics;
using System.Runtime.CompilerServices;
using Maxy.Runtime;

if (args.Contains("--native") && RuntimeFeature.IsDynamicCodeSupported)
    throw new Exception("Test requires a native host");
using var game = GameProject.OpenStatic<Sandbox.GameModule>(AppContext.BaseDirectory, "Sandbox");
var module = game.Module;
var dir = Directory.CreateTempSubdirectory("MaxyChecks-");
var path = Path.Combine(dir.FullName, "copy.scene");
try
{
    using (var typed = new NativeProbeModule()) TypedChecks.Verify(typed, "Point", path);
    var gallery = game.Scene;
    if (gallery.Items.Any(n => n.Components.Count != 0)) throw new Exception("Unwanted sample behaviour");
    var index = Array.FindIndex(gallery.Items, n => n.Kind == "Torus");
    var ring = gallery.Items[index];
    gallery.Items[index] = ring with { EditorIcon = "Star", SnapshotSource = "Prefabs/Ring.prefab", Components = new() { ["Spin"] = new() { ["Speed"] = 30 } } };
    gallery.Save(path);
    var restored = Document.Load(path, module);
    if (restored.Items[index].Network != new NetworkSettings(SyncAnimator: true) ||
        module.CanNetwork(restored, restored.Items.Single(n => n.Kind == "Visitor")))
        throw new Exception("AOT network settings roundtrip or player template eligibility");
    foreach (var invalid in new NetworkSettings[] { new(SyncRate: 21), new(VisibilityRange: float.NaN),
        new(OwnerNumber: 17), new(SyncTransform: false), new(SyncRigidbody: true) })
    {
        var broken = new Document([gallery.Items.Single(n => n.Id == ring.Parent), ring with { Network = invalid }]);
        try { broken.Validate(); throw new Exception("Invalid network settings accepted"); }
        catch (InvalidDataException) { }
    }
    Console.WriteLine("PASS network settings roundtrip, range checks and body hierarchy");
    if (Playback.Icon(module, "Spin")?.Key != "Rotate" || restored.Items[index] is not { EditorIcon: "Star", SnapshotSource: "Prefabs/Ring.prefab" })
        throw new Exception("AOT icon metadata roundtrip");
    var settings = new BuildSettings(Backend: BuildBackend.NativeAot, WindowTitle: "原生检查")
    {
        Lighting = new(RealtimeGI: true, SunElevation: 24, Exposure: 1.2f)
    };
    settings.Save(dir.FullName);
    if (BuildSettings.Load(dir.FullName) != settings) throw new Exception("Settings roundtrip");
    using var run = Playback.Start(module, restored);
    var initial = Playback.Build(module, restored, run, 0).ToArray();
    for (int i = 0; i < 60; i++) run.Step(Vector2.Zero);
    var result = Playback.Build(module, restored, run, 1);
    if (initial.Length != result.Count || initial.SequenceEqual(result)) throw new Exception("Static script did not affect geometry");
    var parent = new Node("Parent", "Cube") { Inactive = true };
    var child = new Node("Child", "Torus") { Parent = parent.Id, Components = new() { ["Spin"] = new() } };
    var hidden = new Document([parent, child]);
    var visible = new Document([parent with { Inactive = false }, child]);
    using var session = Playback.Start(module, hidden);
    float Angle() => Playback.VisualState(hidden, session).Scene.Items[1].Yaw;
    session.Step(Vector2.Zero);
    if (Angle() != 0 || !hidden.InactiveIds().Contains(child.Id) ||
        ((ISceneGeometry)module).WorldVertices(hidden, null, 0, 1).Length != 0)
        throw new Exception("Inactive subtree rendered or advanced");
    Playback.ApplyEdit(module, session, hidden, visible);
    session.Step(Vector2.Zero);
    var angle = Angle();
    if (angle == 0) throw new Exception("Child failed to start");
    Playback.ApplyEdit(module, session, visible, hidden);
    session.Step(Vector2.Zero);
    if (Angle() != angle) throw new Exception("Inactive child continued updating");
    Console.WriteLine("PASS icon metadata, inactive parent, geometry and script resume");
    Console.WriteLine($"PASS dynamicCode={RuntimeFeature.IsDynamicCodeSupported} generated JSON, static component registration, 60 ticks, {result.Count} vertices");
}
finally
{
    File.Delete(path);
    File.Delete(Path.Combine(dir.FullName, "ProjectSettings.json"));
    dir.Delete();
}

public sealed partial class NativeProbeModule : IGameModule, IPlaySession
{
    public Prefab[] Prefabs { get; } = [new("Point", "Point", 1, 1)];
    public string[] Scripts => [];
    public void Validate(Document scene) => scene.Validate();
    public IPlaySession Start(Document scene) => this;
    public List<Maxy.Rendering.Vertex> Build(Document scene, IPlaySession? game, float time, bool preview) => [];
    public string Hint => "";
    public string Hud => "";
    public string? Result => null;
    public void Step(Vector2 input) { }
    public void Dispose() { }
}
