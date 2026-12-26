#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using System.Numerics;
using Maxy.Runtime;

// dotnet run -c Release --file tests/Verify-UiSurface.cs --artifacts-path work/ui-surface
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
static bool Close(Vector2 a, Vector2 b) => Vector2.Distance(a, b) < 1e-4f;
static void RoundTrip(UiSurface surface, Matrix4x4 vp, Vector2 uv, string name)
{
    var point = surface.Point(uv);
    Check(WorldUI.TryProject(point, vp, out var screen) && surface.TryPick(screen, vp, out var hit) &&
        Close(hit.UV, uv) && Vector2.Distance(hit.Pixels, uv * surface.Pixels) < .1f &&
        Vector3.Distance(hit.Position, point) < 1e-4f && hit.FrontFace, name);
}

var near = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1.5f, 1, 20);
var ortho = Matrix4x4.CreateOrthographic(8, 6, 1, 20);
var center = new Vector2(.5f);
var panel = new UiSurface(Matrix4x4.CreateTranslation(0, 0, -5), new(4, 2), new(1024, 512));
Check(panel.Point(Vector2.Zero) == new Vector3(-2, 1, -5), "upper left UV");
Check(panel.Point(Vector2.One) == new Vector3(2, -1, -5), "lower right UV");
foreach (var uv in new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One, center, new Vector2(.125f, .8f) })
{
    RoundTrip(panel, near, uv, $"perspective {uv}");
    RoundTrip(panel, ortho, uv, $"orthographic {uv}");
}
RoundTrip(panel, Matrix4x4.CreatePerspectiveFieldOfView(1, 1, .05f, float.PositiveInfinity),
    new(.3f, .7f), "infinite far plane");
var parent = new Node("parent", "Cube", X: .25f, Z: -6, Yaw: 12, Scale: 1, ScaleY: .75f, ScaleZ: 1.9f);
var child = new Node("screen", "Cube", Pitch: 8, Roll: 15, Scale: -.8f, ScaleY: -1, ScaleZ: -1) { Parent = parent.Id };
var tilted = panel with { World = new Document([parent, child]).Matrix(child) };
var view = Matrix4x4.CreateLookAt(new(3, 1, 4), parent.Translation, Vector3.UnitY);
RoundTrip(tilted, view * near, new(.6f, .15f), "parent, mirrored X, shear and camera");
RoundTrip(tilted, view * ortho, new(.22f, .8f), "tilted orthographic");
var ray = -Vector3.UnitZ;
Check(panel.TryHit(Vector3.Zero, ray * 9, out var direct) && direct.Distance == 5 && direct.FrontFace, "distance in world units");
Check(panel.TryPick(center, near, out var cameraHit) && cameraHit.Distance == 4, "near plane ray origin");
Check(!panel.TryPick(center, near, out _, 3.9f) && panel.TryPick(center, near, out _, 4.1f), "occluder distance");
Check(!(panel with { World = Matrix4x4.CreateTranslation(0, 0, -21) }).TryPick(center, near, out _), "far clip");
Check(!(panel with { World = Matrix4x4.CreateTranslation(0, 0, -.5f) }).TryPick(center, near, out _), "near clip");
Check(!(panel with { World = Matrix4x4.CreateTranslation(0, 0, 1) }).TryPick(center, near, out _), "behind eye");
var back = panel with { World = Matrix4x4.CreateScale(1, 1, -3) * panel.World };
Check(!back.TryPick(center, near, out _), "mirrored Z backface");
Check((back with { DoubleSided = true }).TryHit(new(1, 0, 0), ray, out var rear)
    && !rear.FrontFace && Close(rear.UV, new(.75f, .5f)) && Math.Abs(rear.Distance - 5) < .001f, "two-sided back UV and scale");
Check(!panel.TryHit(new(2.01f, 0, 0), ray, out _), "outside panel");
Check(!panel.TryHit(Vector3.Zero, Vector3.UnitX, out _), "parallel ray");
Check(!panel.TryHit(Vector3.Zero, Vector3.Zero, out _), "empty ray");
Check(!panel.TryHit(Vector3.Zero, ray, out _, float.NaN), "invalid occlusion limit");
Check(!panel.TryHit(Vector3.Zero, new(float.NaN), out _), "invalid direction");
Check(!panel.TryPick(center, default, out _), "singular camera");
Check(!panel.TryPick(new(-.2f, .5f), near, out _), "outside viewport");
Check(!panel.TryPick(new(float.NaN), near, out _), "nonfinite viewport");
Check(!(panel with { Pixels = new(800, 0) }).TryPick(center, near, out _), "empty texture");
Check(!(panel with { Size = new(float.PositiveInfinity) }).TryPick(center, near, out _), "infinite extent");
Check(!(panel with { World = Matrix4x4.CreateScale(1, 0, 1) }).TryPick(center, near, out _), "singular world");
Check(!(panel with { World = near }).TryPick(center, near, out _), "nonaffine world");
