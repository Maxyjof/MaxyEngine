#:project ../samples/GeometryGallery/GeometryGallery.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-GeometryViews.cs -- work/views NVIDIA
// The optional second argument selects a Vulkan device by case-insensitive substring.
if (args.Length > 2) throw new ArgumentException("Expected [new output directory] [device]");
var folder = args.Length > 0 ? Directory.CreateDirectory(args[0]).FullName : null;
using var renderer = new Renderer(false, args.ElementAtOrDefault(1));
if (!renderer.SupportsVirtualGeometry) throw new NotSupportedException(renderer.Adapter);
const int Width = 1280, Height = 720;
var pixels = new int[Width * Height];
var gallery = Maxy.Samples.SculptureGallery.Create();
var mesh = new StaticMesh(gallery);
var direct = new LightingSettings(Shadows: false, Fog: 0);
var streamed = direct with { VirtualGeometry = true, GeometryError = 4, GeometryPages = 4096 };
var near = Camera(new(0, 3.10f, 10.8f), new(0, 1.95f, 5));
var far = Camera(new(0, 13, 17.4f), new(0, 1, .4f));
Console.WriteLine($"{renderer.Adapter}, {Width}x{Height}, {mesh.VertexCount / 3} source triangles");
if (renderer.GeometryView != GeometryView.Shaded) throw new Exception("Diagnostics enabled by default");

renderer.Lighting = direct;
Draw(near, GeometryView.Shaded);
var original = pixels.ToArray();
Draw(near, GeometryView.Triangles);
if (pixels.AsSpan().SequenceEqual(original)) throw new Exception("Direct triangle mode missing");
var directTriangles = pixels.ToArray();
Draw(near, GeometryView.Meshlets);
var missing = pixels.ToHashSet();
if (!missing.Contains(Rgb(0x878F9C)) || missing.Count > 2)
    throw new Exception("No virtual geometry must produce neutral meshlets");
Draw(near, GeometryView.Shaded, preview: true);
var thumbnail = pixels.ToArray();
Draw(near, GeometryView.Triangles, preview: true);
if (!pixels.AsSpan().SequenceEqual(thumbnail)) throw new Exception("Preview changed while inspecting");
Draw(near, GeometryView.Shaded);
if (!pixels.AsSpan().SequenceEqual(original)) throw new Exception("Shading not restored");
Console.WriteLine("PASS ordinary draw, neutral fallback, thumbnail isolation, restored shading");

renderer.Lighting = streamed;
var distant = Settle(far, GeometryView.Levels);
CheckLevels(distant);
Save("far-levels");
Report("far", distant);
if (distant.MiddlePages == 0 || distant.FinePages == 0)
    throw new Exception("Missing intermediate levels");
var paintings = new List<int[]>();
GeometryStats close = default;
foreach (var mode in Enum.GetValues<GeometryView>())
{
    close = Settle(near, mode);
    if (mode == GeometryView.Levels) CheckLevels(close);
    if (paintings.Any(p => p.AsSpan().SequenceEqual(pixels)) || pixels.Distinct().Take(3).Count() < 3)
        throw new Exception("Blank or duplicate view " + mode);
    paintings.Add(pixels.ToArray());
    Save("near-" + mode.ToString().ToLowerInvariant());
    var again = Draw(near, mode);
    if (!pixels.AsSpan().SequenceEqual(paintings[^1]) || again.Triangles != close.Triangles)
        throw new Exception("Unstable stationary view " + mode);
    Console.WriteLine($"PASS {mode} stable, {again.Triangles} submitted triangles");
}
Report("near", close);
if (close.Visible >= distant.Visible || close.Visible >= close.Meshlets ||
    (long)close.Triangles * distant.Visible <= (long)distant.Triangles * close.Visible)
    throw new Exception("Expected frustum culling and more detail per visible cluster");
Settle(near, GeometryView.Shaded);
if (!pixels.AsSpan().SequenceEqual(paintings[0])) throw new Exception("Streamed shading changed");
Settle(far, GeometryView.Triangles);
Save("far-triangles");
Settle(near, GeometryView.Triangles);
if (!pixels.AsSpan().SequenceEqual(paintings[(int)GeometryView.Triangles]))
    throw new Exception("Triangle colors changed on camera round trip");
renderer.Lighting = streamed with { GeometryError = 0, GeometryPages = 64 };
var partial = Settle(near, GeometryView.Levels);
CheckLevels(partial);
if (partial.Fallbacks < 1 || partial.BasePages != partial.Fallbacks)
    throw new Exception("Missing page fallback incorrectly marked as full resolution");
Report("pressure", partial);
Save("fallback-levels");
renderer.Lighting = streamed with { GeometryError = 0 };
var full = Settle(near, GeometryView.Levels);
CheckLevels(full);
if (full.Visible != full.FullPages || full.Triangles != full.Visible * 128)
    throw new Exception("Full resolution did not converge");
Settle(near, GeometryView.Triangles);
if (!pixels.AsSpan().SequenceEqual(directTriangles))
    throw new Exception("Full detail addressing differs from direct draw");
renderer.Lighting = direct;
Draw(near, GeometryView.Shaded);
if (!pixels.AsSpan().SequenceEqual(original)) throw new Exception("Direct shading changed after streaming");
Console.WriteLine("PASS level colors, frustum culling, camera round trip, cache pressure, full detail, restore");

// The central front sculpture consists of complete 8x8 grid tiles. Isolate its
// knot and sphere so frustum culling cannot account for a lower triangle count.
const int floor = 256 * 256 * 6;
const int pedestal = 96 * (16 + 8) * 6;
const int sculpture = (160 * 56 + 64 * 32) * 6;
mesh = new StaticMesh(gallery.AsSpan(floor + 7 * (pedestal + sculpture) + pedestal, sculpture));
renderer.Lighting = streamed with { GeometryError = 12 };
var target = new Vector3(0, 2.03f, 5);
GeometryStats Sculpture(string label, float distance)
{
    var camera = Camera(target + Vector3.UnitZ * distance, target);
    var stats = Settle(camera, GeometryView.Levels);
    CheckLevels(stats);
    Save(label + "-levels");
    Settle(camera, GeometryView.Triangles);
    Save(label + "-triangles");
    Report(label, stats);
    if (stats.Visible != stats.Meshlets || stats.Misses > 0)
        throw new Exception("Sculpture must remain entirely in frame and resident");
    return stats;
}
var distantSculpture = Sculpture("sculpture-far", 16);
var closeSculpture = Sculpture("sculpture-near", 5.5f);
if (closeSculpture.Triangles <= distantSculpture.Triangles ||
    closeSculpture.Visible != distantSculpture.Visible)
    throw new Exception("Expected more triangles on approach with identical cluster count");
Console.WriteLine("PASS increased triangle detail with all sculpture clusters visible");

static Matrix4x4 Camera(Vector3 eye, Vector3 target) =>
    Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) *
    Matrix4x4.CreatePerspectiveFieldOfView(.75f, (float)Width / Height, .08f, 120);

static int Rgb(int rgb) => rgb | unchecked((int)0xFF000000);
static void Report(string name, GeometryStats g) => Console.WriteLine(
    $"{name}: {g.Visible}/{g.Meshlets} clusters, {g.Triangles} triangles, {(double)g.Triangles/g.Visible:F2} per visible cluster, " +
    $"levels {g.BasePages}/{g.MiddlePages}/{g.FinePages}/{g.FullPages}, {g.Fallbacks} fallbacks");

void CheckLevels(GeometryStats g)
{
    int[] counts = [g.BasePages, g.MiddlePages, g.FinePages, g.FullPages];
    int[] colors = [Rgb(0x447DFA), Rgb(0x20D9B4), Rgb(0xFFBE38), Rgb(0xFF5C59)];
    var palette = pixels.ToHashSet();
    int drawn = 0;
    for (int i = 0; i < colors.Length; ++i)
    {
        if (!palette.Remove(colors[i])) continue;
        if (counts[i] == 0) throw new Exception($"Unsubmitted level {i} shown");
        drawn++;
    }
    // Some submitted clusters are occluded and therefore have no pixels.
    if (drawn == 0 || palette.Count > 1) throw new Exception("Unexpected level palette");
}

unsafe GeometryStats Draw(Matrix4x4 camera, GeometryView mode, bool preview = false)
{
    renderer.GeometryView = mode;
    fixed (int* address = pixels)
        renderer.Draw(mesh, camera, preview ? -1 : 6, false, Width, Height, (nint)address, Width * 4);
    var g = renderer.Geometry;
    if (g.Active && (g.BasePages < 0 || g.Visible != g.BasePages + g.MiddlePages + g.FinePages + g.FullPages))
        throw new Exception("Visible page counts disagree");
    return g;
}

GeometryStats Settle(Matrix4x4 camera, GeometryView mode)
{
    var timer = Stopwatch.StartNew();
    while (timer.Elapsed.TotalSeconds < 30)
    {
        var g = Draw(camera, mode);
        if (g.Active && !renderer.GeometryPending && g.Uploads == 0) return g;
    }
    throw new Exception("No convergence for " + mode);
}

void Save(string name)
{
    if (folder == null) return;
    using var bitmap = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
    Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    using var file = new FileStream(Path.Combine(folder, name + ".png"), FileMode.CreateNew);
    data.SaveTo(file);
}
