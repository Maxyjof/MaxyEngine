#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using Maxy.Rendering;
using Maxy.Runtime;
using System.Numerics;
using System.Runtime.InteropServices;

// Two existing projects, no project creation or export. Run from the repository root.
if (args.Length != 2) throw new ArgumentException("Expected paths to the ray-tracing template and the coast UI demo.");
const int W = 1280, H = 800;
static void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS " + label);
}
static unsafe byte[] Draw(Renderer gpu, List<Vertex> mesh, Matrix4x4 camera, LightingSettings light)
{
    gpu.Lighting = light;
    byte[] pixels = new byte[W * H * 4];
    fixed (byte* dest = pixels)
        gpu.Draw(CollectionsMarshal.AsSpan(mesh), MotionMesh.Ranges(mesh), camera, 19, false, W, H, (nint)dest, W*4);
    return pixels;
}
static int Changed(byte[] a, byte[] b)
{
    int n = 0;
    for (int i=0; i<a.Length; i+=4)
        if (Math.Abs(a[i]-b[i])+Math.Abs(a[i+1]-b[i+1])+Math.Abs(a[i+2]-b[i+2]) > 12) n++;
    return n;
}

Check(ProjectTemplate.All.Single(t => t.Category == "渲染").Id == "ray-tracing", "one rendering template");
using var gallery = GameProject.Open(args[0]);
using var tour = Playback.Start(gallery.Module, gallery.Scene);
var settings = BuildSettings.Load(gallery.Root).Lighting;
Check(settings is { Reflections:true, HardwareRayTracing:true, RayTracedShadows:true, Shadows:true,
    RealtimeGI:true, ScreenGI:true, Denoise:true }, "showcase defaults");
var camera = GameCamera.Projection(gallery.Module,gallery.Scene,tour,1.6f);
var mesh = Playback.Build(gallery.Module,gallery.Scene,tour,0);
Check(gallery.Module is IGameCamera lens && lens.EditorOrbit(gallery.Scene) != null, "editor framing");
GameCamera.Drag(GameCamera.LookTarget(gallery.Scene,tour)!, 80, 20);
var next = GameCamera.Projection(gallery.Module,gallery.Scene,tour,1.6f);
tour.Step(-Vector2.UnitY);
Check(camera != next && next != GameCamera.Projection(gallery.Module,gallery.Scene,tour,1.6f), "orbit and dolly");
using var renderer = new Renderer();
Console.WriteLine(renderer.Adapter);
var light = settings with { ScreenGI=false };
var full = Draw(renderer,mesh,camera,light);
if (renderer.SupportsRayQuery)
{
    Check(renderer.UsingHardwareRayTracing, "hardware backend active");
    int shadow = Changed(full,Draw(renderer,mesh,camera,light with { RayTracedShadows=false }));
    Check(shadow > 300, $"soft shadows change {shadow} pixels");
}
var matte = Draw(renderer,mesh,camera,light with { Reflections=false });
using (var fallback = new Renderer(false))
{
    var sw = Draw(fallback,mesh,camera,light);
    Check(fallback.ReflectionsActive && !fallback.UsingHardwareRayTracing && Changed(sw,matte)>10000,
        "software reflection fallback");
    Check(Changed(sw,Draw(fallback,mesh,camera,light with { RayTracedShadows=false }))==0, "shadow map fallback");
}

// In the fixed coast view, isolate the probe contribution on the central plinth.
// Exclude geometry edges by requiring identical underlying unlit neighbours.
using var coast = GameProject.Open(args[1]);
using var visitor = Playback.Start(coast.Module,coast.Scene);
var fixedView = GameCamera.Projection(coast.Module,coast.Scene,visitor,1.6f);
var coastMesh = Playback.Build(coast.Module,coast.Scene,visitor,0);
var probes = new LightingSettings(RealtimeGI:true, ScreenGI:false, Shadows:false);
var gi = Draw(renderer,coastMesh,fixedView,probes);
var plain = Draw(renderer,coastMesh,fixedView,probes with { RealtimeGI=false });
int worst = 0, count = 0;
for (int y=354; y<389; ++y)
for (int x=574; x<716; ++x)
{
    int i = (y*W + x)*4;
    if (!plain.AsSpan(i,3).SequenceEqual(plain.AsSpan(i+4,3))) continue;
    count++;
    for (int c=0; c<3; ++c) worst = Math.Max(worst, Math.Abs(gi[i+c]-gi[i+c+4]));
}
Check(count > 3000 && worst is > 0 and < 20, $"coast probe continuity over {count} pairs, largest channel step {worst}");
