#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-ProbeChanges.cs -- <new output directory>
// All comparisons use the unmodified BGRA readback, before PNG encoding.
const int Width = 960, Height = 540, Full = 32 * 16 * 32;
if (args.Length > 1) throw new ArgumentException("Expected one optional image directory");
var output = args.Length == 1 ? Directory.CreateDirectory(args[0]).FullName : null;
using var live = new Renderer();
if (!live.SupportsRealtimeGI) throw new NotSupportedException("Requires Vulkan compute support");
Console.WriteLine(live.Adapter);

static Matrix4x4 Top(float span) =>
    Matrix4x4.CreateLookAt(new(0, 8, 0), Vector3.Zero, -Vector3.UnitZ) *
    Matrix4x4.CreateOrthographic(span, span * Height / Width, .1f, 25);
static Vertex[] Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 rgb) =>
    [new(a,rgb), new(b,rgb), new(c,rgb), new(a,rgb), new(c,rgb), new(d,rgb)];
static Vertex[] Panel(float x, float h, float halfLength, Vector3 tint) =>
    Quad(new(x,0,-halfLength), new(x,h,-halfLength), new(x,h,halfLength), new(x,0,halfLength), tint);
var floor = Quad(new(-14,0,-8),new(-14,0,8),new(14,0,8),new(14,0,-8),new(.82f));
var red = new Vector3(1.4f,.015f,.02f);
var light = new LightingSettings { RealtimeGI=true, ScreenGI=false, Shadows=false, SunIntensity=0, Ambient=.3f, Fog=0 };
var camera = Top(8);

unsafe byte[] Draw(Renderer renderer, Vertex[] mesh)
{
    renderer.Lighting = light;
    var image = new byte[Width * Height * 4];
    fixed (byte* p = image) renderer.Draw(mesh, camera, 8, false, Width, Height, (nint)p, Width * 4);
    return image;
}

byte[] Check(string name, Vertex[] mesh, int min, int max, bool save = false)
{
    var image = Draw(live, mesh);
    int updated = live.LastUpdatedProbes;
    if (updated == 0 && live.LastVoxelBytes != 0 || updated > 0 && updated < Full &&
        live.LastVoxelBytes is <= 0 or >= 4194304)
        throw new Exception($"{name}: unexpected upload {live.LastVoxelBytes}");
    if (updated < min || updated > max)
        throw new Exception($"{name}: {updated} probes outside [{min}, {max}]");
    using var fresh = new Renderer();
    var reference = Draw(fresh, mesh);
    if (fresh.LastUpdatedProbes != Full) throw new Exception("Reference renderer did not initialize all probes");
    if (!image.AsSpan().SequenceEqual(reference))
    {
        int first = image.AsSpan().CommonPrefixLength(reference);
        throw new Exception($"{name}: mismatch at ({first / 4 % Width}, {first / 4 / Width}), channel {first % 4}, live {image[first]}, reference {reference[first]}");
    }
    if (save && output != null)
    {
        using var bitmap = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        Marshal.Copy(image, 0, bitmap.GetPixels(), image.Length);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new FileStream(Path.Combine(output, name + ".png"), FileMode.CreateNew);
        data.SaveTo(stream);
    }
    Console.WriteLine($"{name,-22} {updated,5}/{Full} probes, {live.LastVoxelBytes,7} bytes, pixel exact");
    return image;
}

var emitter = Panel(1.18f,3.2f,3.9f,red);
var divider = Panel(.06f,4.5f,4.2f,new(.12f));
var bare = Check("empty", floor, Full, Full);
Check("static", floor, 0, 0);
var open = Check("probe-open", [..floor,..emitter], 1, Full-1, true);
var closed = Check("probe-closed", [..floor,..emitter,..divider], 1, Full-1, true);
var dark = Check("no-emitter", [..floor,..divider], 1, Full-1);
// Orthographic width 8 m. Measure the central strip 5–22 cm behind a single
// polygon wall. Subtract the same geometry without the emitter to exclude AO.
static double RedGain(byte[] on, byte[] off, int start, int end)
{
    double sum = 0;
    for (int y=Height/2-60; y<Height/2+60; y++)
    for (int x=Width/2+start; x<Width/2+end; x++)
    {
        int i = (x + y*Width)*4 + 2;
        sum += Math.Max(0, on[i] - off[i]);
    }
    return sum / ((end-start)*120);
}
double unblocked = RedGain(open,bare,-20,0);
double blocked = RedGain(closed,dark,-20,0);
double litSide = RedGain(closed,dark,68,88);
Console.WriteLine($"Red gain: open {unblocked:F2}, blocked {blocked:F2}, lit side {litSide:F2}");
if (unblocked < 15 || litSide < 15 || blocked > unblocked*.2+2)
    throw new Exception("Insufficient light or excessive thin-wall leakage");

var moved = Panel(-1.2f,3.2f,3.9f,red);
var color = Panel(-1.2f,3.2f,3.9f,new(1.1f,1,.05f));
Check("restore", [..floor,..emitter], 1, Full-1);
Check("move", [..floor,..moved], 1, Full-1);
Check("recolor", [..floor,..color], 1, Full-1);
Check("delete", floor, 1, Full-1);

// The blocker casts a long shadow onto a bright remote wall. Include both
// direct shadows and changes in indirect light well beyond the local ray length.
camera = Top(24);
light = light with { SunIntensity=1.45f, SunElevation=12, SunAzimuth=90 };
var wall = Panel(-5.5f,2.2f,3.6f,new(.97f,.64f,.3f));
Vertex[] Courtyard(float x) => [..floor,..wall,..Panel(x,2.85f,2.2f,new(.2f))];
var sunny = Check("shadows-off", Courtyard(4.03f), Full, Full);
light = light with { Shadows=true };
var shaded = Check("probe-low-sun", Courtyard(4.03f), Full, Full, true);
if (sunny.AsSpan().SequenceEqual(shaded)) throw new Exception("Shadow toggle did not affect pixels");
var nudged = Check("subvoxel", Courtyard(4.19f), 0, Full-1);
if (shaded.AsSpan().SequenceEqual(nudged)) throw new Exception("Direct shadows stale after subvoxel motion");
Check("move-shadow", Courtyard(1.9f), 1, Full-1);
Check("remove-shadow", [..floor,..wall], 1, Full-1);
light = light with { Shadows=false };
Check("toggle-off", [..floor,..wall], Full, Full);
Console.WriteLine("PASS probe invalidation, exact cold reference, visibility, shadow changes");
