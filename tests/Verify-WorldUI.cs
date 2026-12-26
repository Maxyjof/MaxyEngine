#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using System.Numerics;
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

// dotnet run -c Release --file tests/Verify-WorldUI.cs --artifacts-path work/world-ui-tests
static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static void Expect(Vector3 point, Matrix4x4 camera, Vector2 expected, string name)
{
    var visible = WorldUI.TryProject(point, camera, out var uv);
    Check(visible && Vector2.Distance(uv, expected) < 1e-5f, name);
}

static void Reject(Action action, string name)
{
    try { action(); }
    catch (InvalidDataException) { Console.WriteLine("PASS rejected " + name); return; }
    throw new Exception("Unexpectedly accepted " + name);
}

var perspective = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 2, 1, 100);
Expect(new(0, 0, -2), perspective, new(.5f, .5f), "camera center");
Expect(new(2, 1, -2), perspective, new(.75f, .25f), "aspect and top-left UV origin");
Expect(new(2, 1, -4), perspective, new(.625f, .375f), "perspective foreshortening");
var view = Matrix4x4.CreateLookAt(new(4, 2, 5), new(3, 2, 5), Vector3.UnitY);
Expect(new(2, 3, 5), view * perspective, new(.5f, .25f), "translated and rotated camera");
var ortho = Matrix4x4.CreateOrthographic(8, 4, 1, 100);
Expect(new(-2, -1, -2), ortho, new(.25f, .75f), "orthographic position");
Expect(new(-2, -1, -90), ortho, new(.25f, .75f), "orthographic depth independence");

foreach (var camera in new[] { perspective, ortho })
{
    foreach (var point in new Vector3[]
    {
        new(0, 0, 2), Vector3.Zero, new(0, 0, -.5f), new(0, 0, -101),
        new(-5, 0, -2), new(5, 0, -2), new(0, 3, -2), new(0, -3, -2)
    })
        Check(!WorldUI.TryProject(point, camera, out _),
            $"clipped {(camera == ortho ? "orthographic" : "perspective")} {point}");
}
Check(!WorldUI.TryProject(new(float.NaN, 0, -2), perspective, out _), "nonfinite position");
Check(!WorldUI.TryProject(Vector3.Zero, default, out _), "zero homogeneous divisor");
var invalidCamera = perspective;
invalidCamera.M43 = float.NaN;
Check(!WorldUI.TryProject(new(0, 0, -2), invalidCamera, out _), "nonfinite clip depth");

var target = Guid.NewGuid();
var label = new UiNode { Id = "name", Kind = UiKind.Label, Text = "玩家" };
var world = new UiNode
{
    Id = "tag", Kind = UiKind.Panel, WorldTarget = target, WorldHeight = 2.25,
    X = 7, Y = -9, Children = [label]
};
var screen = new UiNode { Id = "hud", Kind = UiKind.Panel, Anchor = UI.Anchor.BottomRight };
var layout = new UiDocument { Panels = [world, screen] };
var temp = Directory.CreateTempSubdirectory("Maxy-WorldUI-");
try
{
    var root = temp.FullName;
    layout.Save(root);
    var restored = UiDocument.Load(root)!;
    Check(restored.Panels[0].WorldTarget == target && restored.Panels[0].WorldHeight == 2.25,
        "world target and height survive layout serialization");
    var ui = restored.Build();
    Check(ui.Find<UI.Panel>("tag") is { WorldHeight: 2.25, X: 7, Y: -9 } panel &&
          panel.WorldTarget == target && ui.Find<UI.Label>("name")?.Text == "玩家",
        "runtime binding preserves target, world height, pixel offsets and child ID");
    Check(ui.Find<UI.Panel>("hud") is { WorldTarget: null, Anchor: UI.Anchor.BottomRight },
        "screen panel remains independent");

    UiDocument With(UiNode node) => new() { Panels = [node] };
    foreach (var height in new[] { -10000d, 10000d })
        Check(With(world with { WorldHeight = height }).Build().Panels[0].WorldHeight == height,
            $"accepted boundary height {height}");
    foreach (var height in new[] { -10000.1, 10000.1, double.NaN, double.PositiveInfinity })
        Reject(() => With(world with { WorldHeight = height }).Save(root), $"invalid height {height}");
    Reject(() => With(world with { WorldTarget = Guid.Empty }).Save(root), "empty target ID");
    Reject(() => With(world with { Children = [label with { WorldTarget = target }] }).Save(root),
        "world target on child");
    Check(UiDocument.Load(root)!.Panels[0].WorldTarget == target, "invalid saves preserve the previous layout");

    File.WriteAllText(Path.Combine(root, UiDocument.FileName),
        """{"Panels":[{"Id":"tag","Kind":"Panel","WorldTarget":"bad-guid"}]}""");
    Reject(() => UiDocument.Load(root), "malformed serialized target ID");
}
finally { temp.Delete(true); }
