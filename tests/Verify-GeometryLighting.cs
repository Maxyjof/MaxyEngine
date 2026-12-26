#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-GeometryLighting.cs -- [new screenshot directory]
if (args.Length > 1) throw new ArgumentException("Expected at most one output directory");
var folder = args.Length == 1 ? Directory.CreateDirectory(args[0]).FullName : null;
const int W = 960, H = 540;
using var ordinary = new Renderer();
using var virtualized = new Renderer();
if (!virtualized.SupportsVirtualGeometry || !virtualized.SupportsRealtimeGI)
    throw new NotSupportedException("Requires GPU culling, indirect draw and Vulkan compute");
Console.WriteLine($"{virtualized.Adapter}, {W}x{H}, one fine page, screen GI disabled");

// Each surface occupies its own 128-triangle meshlet. Only the first intersects the frustum.
static Vertex[] Patch(Vector3 center, Vector3 u, Vector3 v, Vector3 color, bool mirror = false)
{
    Vector3 normal = Vector3.Normalize(Vector3.Cross(u,v));
    Vertex At(int x, int y) => new(center + u*(x*.25f-1) + v*(y*.25f-1), color,
        mirror ? 1 : 0, mirror ? .03f : .8f, normal);
    var vertices = new List<Vertex>(384);
    for (int y = 0; y < 8; ++y)
    for (int x = 0; x < 8; ++x)
    {
        var a = At(x,y); var b = At(x+1,y); var c = At(x+1,y+1); var d = At(x,y+1);
        vertices.AddRange([a,b,c,a,c,d]);
    }
    return vertices.ToArray();
}

unsafe byte[] Draw(Renderer renderer, Matrix4x4 camera, Vertex[] mesh)
{
    var image = new byte[W*H*4];
    fixed (byte* p = image) renderer.Draw(mesh,camera,6,false,W,H,(nint)p,W*4);
    return image;
}

byte[] Check(string name, Matrix4x4 camera, LightingSettings settings, Vertex[] mesh)
{
    ordinary.Lighting = settings;
    virtualized.Lighting = settings with { VirtualGeometry = true, GeometryPages = 1, GeometryError = 0 };
    var reference = Draw(ordinary,camera,mesh);
    if (ordinary.Geometry.Active) throw new Exception("Reference used virtual geometry");
    byte[] image;
    int frames = 0;
    do
    {
        if (++frames > 4) throw new Exception($"{name}: single visible page did not settle");
        image = Draw(virtualized,camera,mesh);
        var s = virtualized.Geometry;
        if (!s.Active || s.Meshlets != mesh.Length/384 || s.Visible != 1 ||
            s.Triangles is <= 0 or > 128 || s.ResidentPages > 1)
            throw new Exception($"{name}: incorrect primary visibility {s}");
        if (virtualized.UsingHardwareRayTracing != settings.HardwareRayTracing ||
            virtualized.ReflectionsActive != settings.Reflections)
            throw new Exception($"{name}: unexpected reflection path");

        // Check both the initial coarse fallback and the settled frame against the complete scene.
        long error = 0;
        for (int i = 0; i < image.Length; i++) error += Math.Abs(image[i]-reference[i]);
        double mae = error/(W*H*3d);
        Console.WriteLine($"{name,-22} {frames}: visible {s.Visible}/{s.Meshlets}, triangles {s.Triangles}, RGB MAE {mae:F6}");
        if (mae > .05) throw new Exception($"{name}: diverged from ordinary rendering");
    } while (virtualized.GeometryPending);
    if (folder != null)
    {
        using var bitmap = new SKBitmap(W,H,SKColorType.Bgra8888,SKAlphaType.Opaque);
        Marshal.Copy(image,0,bitmap.GetPixels(),image.Length);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
        using var output = new FileStream(Path.Combine(folder,name+".png"),FileMode.CreateNew);
        data.SaveTo(output);
    }
    return image;
}

// Mean channel level in the interior of a 20x20 receiver patch.
static double Mean(byte[] image, int x, int channel = 2)
{
    int sum = 0;
    for (int j = H/2-10; j < H/2+10; ++j)
    for (int i = x-10; i < x+10; ++i)
        sum += image[(j*W+i)*4+channel];
    return sum/400d;
}

var top = Matrix4x4.CreateLookAt(new(0,6,0),Vector3.Zero,-Vector3.UnitZ) *
    Matrix4x4.CreateOrthographic(4,2.25f,.1f,20);
var ground = Patch(Vector3.Zero,new(9,0,0),new(0,0,-9),new(.8f));
var wall = Patch(new(2.25f,1,0),new(0,1,0),new(0,0,5),new(.12f));
var sun = new LightingSettings(SunElevation:45,SunAzimuth:90,Ambient:.3f,Fog:0,ScreenGI:false);
var bright = Check("sun-open",top,sun,ground);
var dark = Check("sun-blocked",top,sun,[..ground,..wall]);
const int Sample = 7*W/8;
double shade = Mean(bright,Sample)-Mean(dark,Sample);
Console.WriteLine($"Offscreen shadow drop {shade:F2}");
if (shade < 40 || Math.Abs(Mean(bright,W/4)-Mean(dark,W/4)) > 1)
    throw new Exception("Expected a local shadow from the culled wall");

var gi = sun with { RealtimeGI = true, Shadows = false, SunIntensity = 0 };
var emitter = Patch(new(3.5f,2,0),new(0,2,0),new(0,0,5),new(1.8f,.01f,.01f));
var blocker = Patch(new(2.25f,2,0),new(0,2,0),new(0,0,5),new(.12f));
var neutral = Check("gi-empty",top,gi,ground);
var open = Check("gi-open",top,gi,[..ground,..emitter]);
var closed = Check("gi-blocked",top,gi,[..ground,..emitter,..blocker]);
var restored = Check("gi-restored",top,gi,[..ground,..emitter]);
double bounce = Mean(open,Sample)-Mean(neutral,Sample);
double loss = Mean(open,Sample)-Mean(closed,Sample);
Console.WriteLine($"Offscreen indirect gain {bounce:F2}, blocker drop {loss:F2}");
if (bounce < 12 || loss < 12 || !open.AsSpan().SequenceEqual(restored))
    throw new Exception("Culled emitter or moving blocker had incorrect indirect illumination");

// At z=4 the primary frustum reaches x=1.72. The red card starts at x=2.75.
// Its mirror image is visible at z=-4 through the mirror at z=0.
const float Fov = .9f;
var front = Matrix4x4.CreateLookAt(new(0,2,6),new(0,2,0),Vector3.UnitY) *
    Matrix4x4.CreatePerspectiveFieldOfView(Fov,(float)W/H,.08f,100);
var glass = Patch(new(0,2,0),new(4,0,0),new(0,2,0),new(.96f),true);
static Vertex[] Card(float x) => Patch(new(x,2,4),new(.5f,0,0),new(0,1,0),new(.98f,.01f,.02f));
static int Pixel(float x) => (int)MathF.Round(W*.5f + H*.5f*x/(10*MathF.Tan(Fov*.5f)));
foreach (bool accelerated in new[]{false,true})
{
    if (accelerated && !virtualized.SupportsRayQuery)
    {
        Console.WriteLine("SKIP hardware mirror: no ray queries");
        continue;
    }
    string path = accelerated ? "ray" : "bvh";
    var reflection = sun with { Shadows=false, SunIntensity=0, Ambient=1,
        Reflections=true, HardwareRayTracing=accelerated };
    var a = Check(path+"-card",front,reflection,[..glass,..Card(3.25f)]);
    var b = Check(path+"-moved",front,reflection,[..glass,..Card(5.5f)]);
    int x0 = Pixel(3.25f), x1 = Pixel(5.5f);
    double left = Mean(b,x0,1)-Mean(a,x0,1), right = Mean(a,x1,1)-Mean(b,x1,1);
    Console.WriteLine($"{path} offscreen mirror green drop {left:F2}, {right:F2}");
    if (left < 30 || right < 30) throw new Exception("Moving card failed to update in mirror");
}
// Swap same-length snapshots, then return to a mutable source. Neither a stale
// page nor cached full-stream vertices may survive the change of ownership.
unsafe byte[] Snapshot(StaticMesh mesh)
{
    var image = new byte[W*H*4];
    fixed (byte* p=image) virtualized.Draw(mesh,top,6,false,W,H,(nint)p,W*4);
    return image;
}
var cyan = ground.Select(v => v with { Color = new(.02f,.8f,.85f) }).ToArray();
var fixedGround = new StaticMesh(ground);
var fixedCyan = new StaticMesh(cyan);
virtualized.Lighting = sun with { VirtualGeometry = true, GeometryError = 0 };
var original = Snapshot(fixedGround);
if (original.AsSpan().SequenceEqual(Snapshot(fixedCyan))) throw new Exception("Static material change was ignored");
if (!original.AsSpan().SequenceEqual(Draw(virtualized,top,ground))) throw new Exception("Stale editable geometry");
virtualized.Lighting = sun with { VirtualGeometry = true, Shadows = false };
Snapshot(fixedCyan);
virtualized.Lighting = sun;
if (!original.AsSpan().SequenceEqual(Snapshot(fixedGround))) throw new Exception("Full stream failed to resume");
virtualized.Dispose();
if (virtualized.AllocatedBytes != 0) throw new Exception("Vulkan allocations not balanced");
Console.WriteLine("PASS immutable and editable mesh swaps, full stream restore and disposal");
Console.WriteLine("PASS offscreen shadows, probe illumination, occlusion and mirror hits with primary culling");
