#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-Pbr.cs -- <optional new screenshot folder>
// Identical orthographic silhouettes isolate the two material controls.
if (args.Length > 1) throw new ArgumentException("Expected at most one screenshot folder");
var folder = args.Length == 1 ? Directory.CreateDirectory(args[0]).FullName : null;
float[] roughness = [.08f, .18f, .32f, .48f, .65f, .82f, 1];
const int Rows = 4, Cell = 192, Height = Rows * Cell;
int width = roughness.Length * Cell;
const float Radius = .84f;
var mesh = new List<Vertex>();
for (int row = 0; row < Rows; row++)
for (int col = 0; col < roughness.Length; col++)
{
    Vector3 center = new(2*col + 1 - roughness.Length, Rows - 1 - 2*row, 0);
    AddSphere(mesh, center, (float)row / (Rows - 1), roughness[col]);
}
Console.WriteLine($"PBR grid {width}x{Height}, {mesh.Count / 3} triangles");
using var renderer = new Renderer();
Console.WriteLine(renderer.Adapter);
var camera = Matrix4x4.CreateLookAt(new(0,0,12), Vector3.Zero, Vector3.UnitY) *
    Matrix4x4.CreateOrthographic(2*roughness.Length, 2*Rows, .1f, 32);
var lighting = new LightingSettings(Sky:false, Shadows:false, SunElevation:32, SunAzimuth:330,
    SunIntensity:1, Ambient:.65f, Fog:0);

unsafe byte[] Draw(LightingSettings settings)
{
    renderer.Lighting = settings;
    var pixels = new byte[width * Height * 4];
    fixed (byte* p = pixels)
        renderer.Draw(CollectionsMarshal.AsSpan(mesh),camera,12,false,width,Height,(nint)p,width*4);
    return pixels;
}

void Save(string name, byte[] pixels)
{
    if (folder == null) return;
    using var bitmap = new SKBitmap(width,Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
    Marshal.Copy(pixels,0,bitmap.GetPixels(),pixels.Length);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
    using var stream = new FileStream(Path.Combine(folder,name+".png"),FileMode.CreateNew);
    data.SaveTo(stream);
}

var ambient = Draw(lighting with { SunIntensity=0 });
var left = Draw(lighting);
var right = Draw(lighting with { SunAzimuth=30 });
Save("pbr-grid",left);
Save("pbr-grid-right",right);

// Subtract a matching no-sun render to remove the environment from the measured
// lobe. Use the red channel of the copper-colored material. All distances below
// are relative to the center of one cell, in framebuffer pixels.
(double center, int peak, double centroidX, int brightArea) Measure(byte[] frame, int row, int col)
{
    int center = 0, count = 0, peak = 0, brightArea = 0;
    double mass = 0, moment = 0;
    for (int y = -72; y < 72; y++)
    for (int x = -72; x < 72; x++)
    {
        double r2 = (x+.5)*(x+.5) + (y+.5)*(y+.5);
        if (r2 > 72*72) continue;
        int offset = ((row*Cell + Cell/2 + y)*width + col*Cell + Cell/2 + x)*4 + 2;
        int direct = frame[offset] - ambient[offset];
        if (r2 <= 8*8) { center += direct; count++; }
        peak = Math.Max(peak,direct);
        if (direct > 45)
        {
            brightArea++;
            mass += direct;
            moment += (x+.5)*direct;
        }
    }
    return ((double)center/count,peak,moment/Math.Max(mass,1),brightArea);
}

var polished = Measure(left,Rows-1,1);
var wider = Measure(left,Rows-1,3);
var matte = Measure(left,Rows-1,roughness.Length-1);
var dielectric = Measure(left,0,1);
var moved = Measure(right,Rows-1,1);
Console.WriteLine($"Center direct red, dielectric {dielectric.center:F2}, metal {polished.center:F2}");
Console.WriteLine($"Metal direct red peaks, r=.18 {polished.peak}, r=1 {matte.peak}");
Console.WriteLine($"Metal area above 45, r=.18 {polished.brightArea}, r=.48 {wider.brightArea} pixels");
Console.WriteLine($"Polished highlight centroid X, left {polished.centroidX:F2}, right {moved.centroidX:F2}");
if (dielectric.center < polished.center + 20)
    throw new Exception("Metallic did not suppress off-specular diffuse light");
if (polished.peak < matte.peak + 20 || polished.brightArea < 8 || wider.brightArea < 2*polished.brightArea)
    throw new Exception("Roughness did not broaden and soften the direct specular lobe");
if (polished.centroidX >= -8 || moved.centroidX <= 8 || Math.Abs(polished.centroidX + moved.centroidX) > 2)
    throw new Exception("Specular highlight did not follow mirrored sunlight");
Console.WriteLine("PASS Vulkan metallic, roughness and moving directional highlights");

static void AddSphere(List<Vertex> output, Vector3 center, float metal, float rough)
{
    const int rings = 32, sides = 64;
    Vertex At(int ring, int side)
    {
        float latitude = MathF.PI * (ring/(float)rings - .5f);
        float longitude = MathF.Tau * (side % sides) / sides;
        var (y, radial) = MathF.SinCos(latitude);
        var (x, z) = MathF.SinCos(longitude);
        Vector3 normal = new(radial*x, y, radial*z);
        return new(center + normal*Radius,new(.82f,.34f,.115f),metal,rough,normal);
    }
    for (int i = 0; i < rings; i++)
    for (int j = 0; j < sides; j++)
    {
        Vertex a = At(i,j), b = At(i,j+1), c = At(i+1,j+1), d = At(i+1,j);
        if (i != 0) { output.Add(a); output.Add(b); output.Add(c); }
        if (i != rings-1) { output.Add(a); output.Add(c); output.Add(d); }
    }
}
