#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using System.Numerics;
using Maxy.Runtime;

// Run after Verify-Packages.ps1 with its output directory as the first argument.
using var island = GameProject.Open(Path.Combine(args.Single(), "collect-sample"));
using var play = Playback.Start(island.Module, island.Scene);
if (island.Module is not IGameCamera flat || !flat.TopDownEditor(island.Scene))
    throw new Exception("Expected orthographic 2D editing");
foreach (var (direction, count) in new[] { (-Vector2.UnitY,36), (-Vector2.UnitX,67), (Vector2.UnitX,134),
             (Vector2.UnitY,72), (-Vector2.UnitX,134) })
    for (int i=0; i<count; i++) play.Step(direction);
if (play.Result == null || !play.Hud.Contains("6 / 6")) throw new Exception(play.Hud);
Console.WriteLine("PASS 2D " + play.Hud + " " + play.Result);

var views = new HashSet<Matrix4x4>();
foreach (var id in new[] { "first-person", "third-person", "top-down" })
{
    using var project = GameProject.Open(Path.Combine(args[0], id + "-sample"));
    var scene = project.Scene;
    using var game = Playback.Start(project.Module, scene);
    Matrix4x4 Camera() => GameCamera.Projection(project.Module, scene, game, 1.6f);
    var initial = Camera();
    if (!views.Add(initial) || initial == GameCamera.DefaultProjection(1.6f)) throw new Exception(id);
    for (int i=0; i<80; i++) game.Step(-Vector2.UnitY);
    var blocked = Camera();
    for (int i=0; i<20; i++) game.Step(-Vector2.UnitY);
    if (blocked == initial || Camera() != blocked) throw new Exception("Plinth collision " + id);
    if (id != "top-down")
    {
        GameCamera.Drag(GameCamera.LookTarget(scene, game)!, 120, 20);
        if (Camera() == blocked) throw new Exception("Look input " + id);
    }
    Console.WriteLine("PASS " + id + " camera and movement");
}
