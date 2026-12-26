#:project ../samples/GeometryGallery/GeometryGallery.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-VirtualGeometry.cs -- <optional new output directory>
if (args.Length > 1) throw new ArgumentException("Expected at most one output directory");
var folder = args.Length == 1 ? Directory.CreateDirectory(args[0]).FullName : null;
const int Width = 1280, Height = 720, PageTriangles = 128;
var mesh = new StaticMesh(Maxy.Samples.SculptureGallery.Create());
int triangles = mesh.VertexCount / 3;
int pages = triangles / PageTriangles;
if (triangles % PageTriangles != 0 || pages > 8192) throw new Exception("Unexpected mesh dimensions");
using var renderer = new Renderer();
Console.WriteLine($"{renderer.Adapter}, {Width}x{Height}, {triangles:N0} triangles, {pages} meshlets");
if (!renderer.SupportsVirtualGeometry) throw new NotSupportedException("Virtual geometry unavailable");
var pixels = new byte[Width*Height*4];
var baseline = new LightingSettings(Shadows:false, Fog:0, SunAzimuth:320, SunElevation:38,
    Ambient:.8f, SunIntensity:1.1f);
var exact = baseline with { VirtualGeometry=true, GeometryError=0, GeometryPages=pages };
var path = exact with { GeometryError=4 };
var pressure = exact with { GeometryPages=64 };
var samples = new List<string>
{
    "view,frame,draw_ms,gpu_ms,meshlets,visible,triangles,batches,resident_pages,resident_bytes,misses,fallbacks,uploads,evictions,vulkan_bytes"
};
int evictions = 0;
var near = Camera(1);
var far = Camera(0);

Draw(near, baseline);
var reference = pixels.ToArray();
Save("geometry-reference");
Measure("direct near", near, baseline);
long started = Stopwatch.GetTimestamp();
var cold = Draw(near, exact);
var first = Stopwatch.GetElapsedTime(started);
if (!cold.Active) Compare(reference, "async temporary direct draw", .01);
while (!cold.Active && renderer.GeometryPending && Stopwatch.GetElapsedTime(started).TotalSeconds < 15)
    cold = Draw(near, exact);
Console.WriteLine($"Initial draw {first.TotalMilliseconds:F3} ms, cache hit: {renderer.GeometryCacheHit}");
Console.WriteLine($"First virtual frame incl. background preparation: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F3} ms");
Report("near cold", cold);
if (cold.Misses == 0 || cold.Fallbacks == 0 || cold.Triangles == 0)
    throw new Exception("Expected visible coarse geometry while detail pages are missing");
Save("geometry-fallback");
Compare(reference, "cold fallback", 2);
var full = Settle("near exact", near, exact);
if (full.Misses != 0 || full.Fallbacks != 0 || full.Triangles != full.Visible*PageTriangles ||
    full.Visible >= pages || full.ResidentPages == 0)
    throw new Exception("Zero-error view failed to stream all visible details or cull hidden pages");
Compare(reference, "zero error", .01);
Save("geometry-near");
var archivePath = renderer.GeometryArchivePath ?? throw new Exception("No disk geometry generated");
Measure("indirect near", near, exact);

// Compare the same far camera to a direct full-resolution draw. Reduced submission
// must come from simplification of visible pages, not just frustum culling.
Draw(far, baseline);
var distantReference = pixels.ToArray();
Measure("direct far", far, baseline);
var distant = Settle("far reduced", far, exact with { GeometryError=32 });
Compare(distantReference, "far LOD", 2);
Save("geometry-far");
if (distant.Triangles >= distant.Visible*PageTriangles*.9)
    throw new Exception("Insufficient simplification of visible meshlets");

var start = Settle("path start", far, path);
var startImage = pixels.ToArray();
Console.WriteLine($"Middle LOD pages: {start.MiddlePages}, fine LOD pages: {start.FinePages}");
if (start.FinePages == 0) throw new Exception("No fine cut selected");
if (start.MiddlePages == 0) throw new Exception("No middle detail selected");
Measure("indirect far", far, path);
Fly("approach", false);
var close = Settle("path close", near, path);
if (close.Visible >= start.Visible || close.Triangles * (long)start.Visible <= start.Triangles * (long)close.Visible)
    throw new Exception("Expected fewer visible pages and greater detail per visible page on approach");
Fly("retreat", true);
var end = Settle("path return", far, path);
if (end.Triangles != start.Triangles || end.Visible != start.Visible)
    throw new Exception("Detail selection changed after returning to original viewpoint");
Compare(startImage, "round trip", .01);

// Deliberately disjoint, short frusta and a small cache. Force eviction, then
// require streaming to stop even though the visible pages exceed the budget.
var left = Side(-5);
var right = Side(5);
var loaded = Settle("left", left, pressure);
if (loaded.ResidentPages != pressure.GeometryPages || loaded.Fallbacks == 0)
    throw new Exception("Test did not exceed the detail budget");
evictions = 0;
var shifted = Settle("right", right, pressure);
if (shifted.ResidentBytes >= full.ResidentBytes) throw new Exception("Cache allocation did not shrink");
if (evictions == 0 || shifted.Uploads != 0 || shifted.Evictions != 0 ||
    shifted.Fallbacks == 0 || shifted.Visible >= pages)
    throw new Exception("Expected eviction, stable fallback and frustum culling after lateral shift");
Console.WriteLine($"Lateral shift: {evictions} evictions");
Draw(near, baseline);
Compare(reference, "disabled", .01);
renderer.Lighting = exact;
// Switch back to an ordinary draw while a disk index is still in flight.
unsafe
{
    fixed (byte* p = pixels)
        renderer.DrawGeometryArchive(archivePath, near, 6, false, Width, Height, (nint)p, Width*4);
}
Draw(near, baseline);
if (renderer.GeometryPending || renderer.GeometryArchivePath != null)
    throw new Exception("Stale geometry work survived disable");
Compare(reference, "archive cancellation", .01);
renderer.Lighting = exact;
int reads = 0, peak = 0, waited = 0;
long headerStart = Stopwatch.GetTimestamp();
unsafe
{
    fixed (byte* p = pixels)
    {
        while (Stopwatch.GetElapsedTime(headerStart).TotalSeconds < 15)
        {
            renderer.DrawGeometryArchive(archivePath, near, 6, false, Width, Height, (nint)p, Width*4);
            var stats = renderer.Geometry;
            if (stats.Building) ++waited;
            peak = Math.Max(peak, stats.PrefetchPages);
            if (stats.DiskReads > 64 || stats.PrefetchPages > 128) throw new Exception($"Disk budget exceeded: {stats}");
            reads += stats.DiskReads;
            if (!renderer.GeometryPending) break;
        }
    }
}
Console.WriteLine($"Archive indexing: {waited} background frames, peak {peak} prefetched pages, {reads} consumed, {renderer.Geometry.Misses} misses");
if (peak == 0 || reads != full.ResidentPages || renderer.GeometryPending || !renderer.GeometryCacheHit || renderer.Geometry.Misses > 0)
    throw new Exception("Disk-only page streaming did not converge");
Compare(reference, "disk-only draw", .01);
Console.WriteLine($"PASS disk-only: {reads} page reads, {new FileInfo(archivePath).Length} bytes on disk");
renderer.Lighting = pressure;
unsafe
{
    fixed (byte* p = pixels)
    {
        renderer.DrawGeometryArchive(archivePath, near, 6, false, Width, Height, (nint)p, Width*4);
        var reduced = renderer.Geometry;
        if (reduced.ResidentPages != 64 || reduced.DiskReads != 0 || reduced.PrefetchPages != 0)
            throw new Exception($"Budget change discarded resident pages: {reduced}");
        renderer.Lighting = exact;
        renderer.DrawGeometryArchive(archivePath, near, 6, false, Width, Height, (nint)p, Width*4);
        if (renderer.Geometry.PrefetchPages == 0) throw new Exception("No requests after raising budget");
    }
}
Draw(near, baseline);
Compare(reference, "page cancellation", .01);
Console.WriteLine("PASS archive switch, budget shrink and cancellation during read-ahead");
if (folder != null)
{
    using var csv = new StreamWriter(new FileStream(Path.Combine(folder,"geometry.csv"),FileMode.CreateNew));
    foreach (var sample in samples) csv.WriteLine(sample);
}
Console.WriteLine("PASS GPU culling, indirect drawing, LOD, streaming, budget pressure and camera round trip");

static Matrix4x4 Camera(float t)
{
    Vector3 target = Vector3.Lerp(new(0,1,.4f),new(0,1.95f,5),t);
    Vector3 offset = Vector3.Lerp(new(0,12,17),new(0,1.15f,5.8f),t);
    return Matrix4x4.CreateLookAt(target+offset,target,Vector3.UnitY) *
           Matrix4x4.CreatePerspectiveFieldOfView(.75f,(float)Width/Height,.08f,120);
}

static Matrix4x4 Side(float x) =>
    Matrix4x4.CreateLookAt(new(x,2,10),new(x,2,5),Vector3.UnitY) *
    Matrix4x4.CreateOrthographic(5,4.6f,.1f,7);

unsafe GeometryStats Draw(Matrix4x4 camera, LightingSettings options)
{
    renderer.Lighting = options;
    fixed (byte* p=pixels)
        renderer.Draw(mesh,camera,6,false,Width,Height,(nint)p,Width*4);
    var g = renderer.Geometry;
    if (!g.Active && renderer.GeometryPending) return g;
    if (g.Active != options.VirtualGeometry) throw new Exception("Unexpected rendering path");
    if (g.Active && (g.Meshlets != pages || g.Visible <= 0 || g.Visible > g.Meshlets ||
        g.Triangles <= 0 || g.Triangles > g.Visible*PageTriangles || g.DrawCalls <= 0 ||
        g.ResidentBytes <= 0 || g.ResidentPages > options.GeometryPages || g.Uploads > 64))
        throw new Exception($"Invalid geometry statistics: {g}");
    return g;
}

GeometryStats Settle(string name, Matrix4x4 camera, LightingSettings options)
{
    int uploaded = 0;
    for (int i=1; i<=pages/32+60; ++i)
    {
        var stats = Draw(camera,options);
        if (!stats.Active && renderer.GeometryPending && i < 40) continue;
        uploaded += stats.Uploads;
        evictions += stats.Evictions;
        if (renderer.GeometryPending || stats.Uploads > 0) continue;
        Report($"{name} ({i} frames, {uploaded} uploads)",stats);
        return stats;
    }
    throw new Exception($"No convergence for {name}");
}

static void Report(string label, GeometryStats g) =>
    Console.WriteLine($"{label}: visible {g.Visible}/{g.Meshlets}, {g.Triangles} triangles, {g.DrawCalls} batches, " +
        $"{g.ResidentPages} pages, {g.ResidentBytes} bytes, {g.Misses} misses, {g.Fallbacks} fallbacks");

void Fly(string label, bool reverse)
{
    int misses=0, fallbacks=0, uploaded=0;
    for (int i=1; i<=16; ++i)
    {
        var camera = Camera(reverse ? 1-i/16f : i/16f);
        long begin = Stopwatch.GetTimestamp();
        var g = Draw(camera,path);
        Record(label,i,Stopwatch.GetElapsedTime(begin).TotalMilliseconds,g);
        misses += g.Misses;
        fallbacks += g.Fallbacks;
        uploaded += g.Uploads;
        if (i==8 && !reverse) Save("geometry-mid");
    }
    Console.WriteLine($"{label}: 16 frames, {misses} misses, {fallbacks} fallbacks, {uploaded} uploads");
}

void Record(string label, int index, double elapsed, GeometryStats g)
{
    if (folder == null) return;
    samples.Add(FormattableString.Invariant(
        $"{label},{index},{elapsed:F6},{renderer.GpuMilliseconds:F6},{g.Meshlets},{g.Visible},{g.Triangles},{g.DrawCalls},{g.ResidentPages},{g.ResidentBytes},{g.Misses},{g.Fallbacks},{g.Uploads},{g.Evictions},{renderer.AllocatedBytes}"));
}

void Measure(string label, Matrix4x4 camera, LightingSettings options)
{
    var wall = new List<double>();
    var gpu = new List<double>();
    for (int i=0; i<40; i++)
    {
        long begin = Stopwatch.GetTimestamp();
        var g = Draw(camera,options);
        double ms = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        if (i<10) continue;
        if (g.Active && (g.Uploads != 0 || g.Evictions != 0)) throw new Exception("Cache churn at rest");
        Record(label,i-9,ms,g);
        wall.Add(ms);
        if (renderer.GpuMilliseconds is double time) gpu.Add(time);
    }
    static string Distribution(List<double> values)
    {
        if (values.Count != 30) return "unavailable";
        values.Sort();
        return $"median {(values[14]+values[15])/2:F3} ms, P95 {values[28]:F3} ms";
    }
    Console.WriteLine($"{label} (10 warmup + 30): Draw incl. wait/readback {Distribution(wall)}, GPU {Distribution(gpu)}");
}

void Compare(byte[] other, string label, double maxError)
{
    long error=0;
    for (int i=0; i<pixels.Length; i+=4)
        for (int c=0; c<3; c++) error += Math.Abs(pixels[i+c]-other[i+c]);
    double mae=error/(Width*Height*3d);
    Console.WriteLine($"{label}: RGB MAE {mae:F5}");
    if (mae>maxError) throw new Exception($"Unexpected {label} image difference");
}

void Save(string name)
{
    if (folder == null) return;
    using var bitmap = new SKBitmap(Width,Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
    Marshal.Copy(pixels,0,bitmap.GetPixels(),pixels.Length);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
    using var stream = new FileStream(Path.Combine(folder,name+".png"),FileMode.CreateNew);
    data.SaveTo(stream);
}
