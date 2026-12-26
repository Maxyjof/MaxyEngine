using System.Numerics;
using Maxy.Rendering;
using Maxy.Runtime;

using var generated = new Generated();
using var reflected = new ReflectionModule();
IBehaviourProvider provider = generated; // Compilation must fail if the generator didn't run.
var actual = Playback.Catalog(generated);
var expected = Playback.Catalog(reflected);
if (Playback.Icon(generated, "Spin")?.Key != "Rotate" || Playback.Icon(generated, "Pulse")?.Path.Length is not > 0)
    throw new Exception("Missing generated icons");
if (actual.Count != expected.Count || actual.Count != 6 ||
    Playback.Title(generated, "Spin") != "自转" || Playback.Unit(generated, "Spin", "Speed") != "°/s" ||
    actual["Bob"]["Amplitude"] != .25f || actual["Pulse"]["Amplitude"] != .15f ||
    actual["Probe"].Count != 2 || actual["Probe"]["event"] != 8 || actual["Empty"].Count != 0)
    throw new Exception("Wrong generated inspector defaults");

foreach (var (script, fields) in expected)
{
    if (Playback.Icon(generated, script) != Playback.Icon(reflected, script) || Playback.Title(generated, script) != Playback.Title(reflected, script) ||
        !fields.OrderBy(p => p.Key).SequenceEqual(actual[script].OrderBy(p => p.Key)))
        throw new Exception($"Inspector mismatch for {script}");
    foreach (var key in fields.Keys)
        if (Playback.Title(generated, script, key) != Playback.Title(reflected, script, key) ||
            Playback.Unit(generated, script, key) != Playback.Unit(reflected, script, key))
            throw new Exception($"Inspector mismatch for {script}.{key}");
}

var path = Path.Combine(Path.GetTempPath(), $"typed-{Guid.NewGuid():N}.scene");
try
{
    TypedChecks.Verify(generated, "Point", path);
    TypedChecks.Verify(reflected, "Point", path);
}
finally { File.Delete(path); }

var point = new Node("Target", "Point") { Components = new() { ["Probe"] = new() { ["Rate"] = 6f } } };
using var session = Playback.Start(generated, new Document([point]));
session.Step(Vector2.Zero);
if (Probe.Result != 48) throw new Exception("Generated setters or factory failed");
Console.WriteLine("PASS generated provider, gallery metadata parity, inherited defaults, escaped identifiers, typed setters");

public class ReflectionModule : IGameModule
{
    public Prefab[] Prefabs { get; } = [new("Point", "Point", 1, 1)];
    public string[] Scripts => [];
    public void Validate(Document scene) => scene.Validate();
    public IPlaySession Start(Document scene) => new Session();
    public List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview) => [];
    public void Dispose() { }

    private sealed class Session : IPlaySession
    {
        public string Hint => "";
        public string Hud => "";
        public string? Result => null;
        public void Step(Vector2 input) { }
        public void Dispose() { }
    }
}

public sealed partial class Generated : ReflectionModule { }
public abstract class BaseProbe : Behaviour
{
    [InspectorLabel("频率", "Hz")]
    public float Rate { get; set; } = 3;
}

[InspectorLabel("测试 \"脚本\"")]
public sealed class Probe : BaseProbe
{
    public static float Result { get; set; }
    public float @event { get; set; }
    public float Ignored { get; private set; }
    public float this[int i] { get => i; set { } }
    public Probe() => @event = 8;
    public override void Update(float deltaSeconds) => Result = Rate * @event;
}

public sealed class Empty : Behaviour { }
internal sealed class Hidden : Behaviour { }
public sealed class Generic<T> : Behaviour { }
public sealed class Parameterized : Behaviour { public Parameterized(int ignored) { } }
