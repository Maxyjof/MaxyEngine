#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-Cascades.cs -- <optional new output directory>
if (args.Length > 1) throw new ArgumentException("Expected at most one screenshot folder");
var folder = args.Length == 1 ? Directory.CreateDirectory(args[0]).FullName : null;
const int W = 960, H = 540;
using var live = new Renderer { UseDistanceField = true };
if (!live.SupportsRealtimeGI) throw new NotSupportedException("Compute support required");
Console.WriteLine(live.Adapter);

var light = new LightingSettings { RealtimeGI = true, ScreenGI = false, Ambient = .3f, SunIntensity = 0, Fog = 0 };
static Vertex[] Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 rgb) =>
    [new(a,rgb),new(b,rgb),new(c,rgb),new(a,rgb),new(c,rgb),new(d,rgb)];
static Vertex[] Floor(float x) => Quad(new(x-24,0,-18),new(x-24,0,18),
    new(x+24,0,18),new(x+24,0,-18),new(.83f));
static Vertex[] Wall(float x, Vector3 color) => Quad(new(x,0,-15),new(x,12,-15),
    new(x,12,15),new(x,0,15),color);
static Matrix4x4 Top(float x, float width) =>
    Matrix4x4.CreateLookAt(new(x,24,0),new(x,0,0),-Vector3.UnitZ) *
    Matrix4x4.CreateOrthographic(width,width*H/W,.1f,60);

unsafe byte[] Draw(Renderer renderer, Matrix4x4 camera, Vertex[] mesh, Vector3 focus)
{
    renderer.GiFocus = focus;
    renderer.Lighting = light;
    var image = new byte[W*H*4];
    fixed (byte* p = image) renderer.Draw(mesh,camera,24,false,W,H,(nint)p,W*4);
    return image;
}

void Save(string name, byte[] image)
{
    if (folder == null) return;
    using var bitmap = new SKBitmap(W,H,SKColorType.Bgra8888,SKAlphaType.Opaque);
    Marshal.Copy(image,0,bitmap.GetPixels(),image.Length);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
    using var stream = new FileStream(Path.Combine(folder,name+".png"), FileMode.CreateNew);
    data.SaveTo(stream);
}

byte[] Compare(string name, Matrix4x4 camera, Vertex[] mesh, Vector3 focus, bool save = false)
{
    var actual = Draw(live,camera,mesh,focus);
    // A new renderer guarantees a full fixed-step trace even on a cache hit in the live path.
    using var cold = new Renderer { UseDistanceField = false };
    var reference = Draw(cold,camera,mesh,focus);
    if (cold.LastFarUpdatedProbes == 0 || cold.LastUpdatedProbes == 0)
        throw new Exception("The reference renderer did not initialize both cascades");
    int i = actual.AsSpan().CommonPrefixLength(reference);
    if (i != actual.Length)
        throw new Exception($"{name}: mismatch at pixel {i/4%W},{i/4/W}, channel {i%4}: {actual[i]} vs {reference[i]}");
    Console.WriteLine($"{name,-24} near {live.LastUpdatedProbes,5}, far {live.LastFarUpdatedProbes,5}, pixel exact");
    if (save) Save(name,actual);
    return actual;
}

// Mean of a short, unobstructed floor strip. Top-down vertical walls are edge-on.
static double Red(byte[] image, int x)
{
    double total = 0;
    for (int y=H/2-48; y<H/2+48; ++y) total += image[4*(y*W+x)+2];
    return total / 96;
}
var red = new Vector3(1.4f,.015f,.02f);
var remoteFloor = Floor(36);
Vertex[] remote = [..remoteFloor,..Wall(39.25f,red)];
var view = Top(36,24);
var bare = Compare("far-base",view,remoteFloor,default);
var glowing = Compare("far-bounce",view,remote,default,true);
double gain = Red(glowing,W/2)-Red(bare,W/2);
Console.WriteLine($"Red gain at x=36 m: {gain:F2}");
if (gain < 15 || live.LastUpdatedProbes != 0 || live.LastFarUpdatedProbes <= 0)
    throw new Exception("Expected isolated far-cascade light transport");
Compare("far-cache",view,remote,default);
if (live.LastUpdatedProbes != 0 || live.LastFarUpdatedProbes != 0) throw new Exception("Static scene invalidated");
var perspective = Matrix4x4.CreateLookAt(new(26,9,22),new(36,3,0),Vector3.UnitY) *
    Matrix4x4.CreatePerspectiveFieldOfView(.96f,(float)W/H,.1f,100);
Compare("far-perspective",perspective,remote,default,true);

// An emitter beyond the near volume should enter smoothly over the 12–13.5 m transition.
// At 120 pixels per metre an abrupt level selection would cause a large single-pixel jump.
var seam = Compare("cascade-blend",Top(13,8),[..Floor(15),..Wall(19.25f,red)],default,true);
double jump = 0;
for (int x=330; x<600; x++) jump=Math.Max(jump,Math.Abs(Red(seam,x+1)-Red(seam,x)));
double ramp = Red(seam,600)-Red(seam,330);
Console.WriteLine($"Transition amplitude {ramp:F2}, largest adjacent-column change {jump:F2}");
if (ramp < 15 || jump > 5) throw new Exception("Missing or discontinuous cascade transition");

// Sweep the focus across a 4 m grid snap while watching the same strip of ground.
Vertex[] boundaryMesh = [..Floor(14),..Wall(21.25f,red)];
double maxStep = 0, previous = double.NaN;
for(int step=-12;step<=12;step++)
{
    var frame=Draw(live,Top(14.75f,8),boundaryMesh,new(2+step*.01f,0,0));
    double value=Red(frame,W/2);
    if(double.IsFinite(previous)) maxStep=Math.Max(maxStep,Math.Abs(value-previous));
    previous=value;
}
Console.WriteLine($"Snap crossing: largest central change {maxStep:F2}");
if(maxStep>6) throw new Exception("Focus movement produced a visible cascade jump");

// Keep both locations in the mesh while moving the view and focus by more than a full volume.
// Blank stale caches alone cannot satisfy the lit destination and exact round-trip checks.
Vertex[] both = [..remote,..Floor(196),..Wall(199.25f,new(1.1f,.9f,.05f))];
var origin = Compare("pre-teleport",view,both,default);
var destination = Compare("teleport",Top(196,24),both,new(160,0,0),true);
if (Red(destination,W/2) < 35 || origin.AsSpan().SequenceEqual(destination))
    throw new Exception("Teleport failed to reveal the destination light");
var back = Compare("return",view,both,default);
if (!back.AsSpan().SequenceEqual(origin)) throw new Exception("Stale probes after returning");

// Exercise sun rays through empty blocks and a near/far update while the shadow caster moves.
light = light with { Shadows=true, SunIntensity=1.1f, SunElevation=22, SunAzimuth=90 };
Vertex[] Courtyard(float x) => [..Floor(12),..Wall(6.25f,new(.85f,.3f,.12f)),..Wall(x,new(.4f))];
var a = Compare("sun-shadow",Top(14,32),Courtyard(13.25f),default);
var b = Compare("sun-moved",Top(14,32),Courtyard(17.25f),default);
if (a.AsSpan().SequenceEqual(b)) throw new Exception("Shadow-casting geometry had no visible effect");
Console.WriteLine("PASS far bounce, blending, teleport, cache and fixed-step equivalence");
