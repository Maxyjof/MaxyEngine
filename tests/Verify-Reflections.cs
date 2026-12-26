#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-Reflections.cs -- [new screenshot directory] [--require-hardware]
bool requireHardware = args.Contains("--require-hardware");
var paths = args.Where(a => a != "--require-hardware").ToArray();
if (paths.Length > 1) throw new ArgumentException("Expected at most one screenshot folder");
var folder = paths.Length == 1 ? Directory.CreateDirectory(paths[0]).FullName : null;
const int W = 960, H = 540;
const float Fov = .9f, RedX = -2.4f, GreenX = 3.35f, MovedX = 5.45f, Half = .52f;
var camera = Matrix4x4.CreateLookAt(new(0,2,6), new(0,2,0), Vector3.UnitY) *
    Matrix4x4.CreatePerspectiveFieldOfView(Fov,(float)W/H,.08f,100);
var lighting = new LightingSettings(Shadows:false, SunAzimuth:20, SunElevation:45,
    SunIntensity:.5f, Fog:0, RealtimeGI:false);
var empty = Room(null);
var scene = Room(GreenX);
var moved = Room(MovedX);
Console.WriteLine($"Mirror scene: {W}x{H}, {scene.Length/3} triangles, GI/shadows off");

// Mirror is z=0. The reflected central ray passes through the virtual image at -z.
// Measure a 20x20 interior patch on each front or reflected back face.
int Pixel(float x, float z) => (int)MathF.Round(W*.5f + H*.5f*x/((6-z)*MathF.Tan(Fov*.5f)));
int directRed = Pixel(RedX,2+Half), mirrorRed = Pixel(RedX,-(2-Half));
int mirrorGreen = Pixel(GreenX,-(4-Half)), shiftedGreen = Pixel(MovedX,-(4-Half));
if (Pixel(GreenX-Half,4-Half) < W) throw new Exception("Green box intersects the camera frustum");

using var renderer = new Renderer();
Console.WriteLine($"{renderer.Adapter}, ray query: {renderer.SupportsRayQuery}");
var off = Draw(renderer,scene,lighting);
Save("off",off);
if (!off.AsSpan().SequenceEqual(Draw(renderer,empty,lighting)))
    throw new Exception("Green geometry changed the primary image with reflections off");
if (ColorBias(off,directRed) < 40) throw new Exception("Red box not visible to camera");

var software = lighting with { Reflections=true };
var hardware = software with { HardwareRayTracing=true };
var reference = Verify(renderer,software,"software");
using (var fallback = new Renderer(false))
{
    if (fallback.SupportsRayQuery) throw new Exception("Device override ignored");
    Compare(reference.original,Draw(fallback,scene,hardware),"Forced software fallback");
}
var candidate = Verify(renderer,hardware,renderer.SupportsRayQuery ? "hardware" : "fallback");
Compare(reference.original,candidate.original,"Static");
Compare(reference.translated,candidate.translated,"Translated");
// The last 36 triangles occupy a separate BLAS at a non-zero base primitive.
// Place valid padding geometry out of view, so both raster and ray outputs must match.
if (renderer.SupportsRayQuery)
{
    var split = new Vertex[(2048+36)*3];
    scene.AsSpan(0,44*3).CopyTo(split);
    for (int i=44*3; i<2048*3; i++) split[i]=scene[i%3] with { Position=scene[i%3].Position+new Vector3(150,0,0) };
    scene.AsSpan(44*3).CopyTo(split.AsSpan(2048*3));
    Compare(reference.original,Draw(renderer,split,hardware),"Split material indices");
    if (renderer.RayBlasCount!=2) throw new Exception("Expected two BLAS chunks");
    int builds=renderer.RayBlasBuildCount, updates=renderer.RayBlasUpdateCount, top=renderer.RayTlasUpdateCount;
    for (int i=2048*3; i<split.Length; i++)
        split[i]=split[i] with { Position=split[i].Position+new Vector3(2,0,0) };
    var rigid=Draw(renderer,split,hardware);
    if (renderer.RayBlasBuildCount!=builds || renderer.RayBlasUpdateCount!=updates || renderer.RayTlasUpdateCount!=top+1)
        throw new Exception("Rigid translation touched a BLAS");
    var rigidRef=(Vertex[])scene.Clone();
    split.AsSpan(2048*3).CopyTo(rigidRef.AsSpan(44*3));
    using var check=new Renderer(false);
    Compare(Draw(check,rigidRef,software),rigid,"TLAS-only move");
    for (int i=2048*3; i<split.Length; i++)
        split[i]=split[i] with { Position=split[i].Position*new Vector3(.8f,1,1) };
    var deformed=Draw(renderer,split,hardware);
    split.AsSpan(2048*3).CopyTo(rigidRef.AsSpan(44*3));
    Compare(Draw(check,rigidRef,software),deformed,"One BLAS refit");
    if (renderer.RayBlasBuildCount!=builds || renderer.RayBlasUpdateCount!=updates+1 || renderer.RayTlasUpdateCount!=top+2)
        throw new Exception("Deformation failed selective refit");
    for(int i=2048*3; i<split.Length; i++) split[i]=split[i] with { Color=new Vector3(.9f,.01f,.01f) };
    var edited=Draw(renderer,split,hardware);
    if (deformed.AsSpan().SequenceEqual(edited) || renderer.RayTlasUpdateCount!=top+2 ||
        renderer.RayBlasBuildCount!=builds || renderer.RayBlasUpdateCount!=updates+1)
        throw new Exception("Material edits should be visible without AS updates");
    Save("hardware-deformed",deformed);
    Console.WriteLine("PASS 2084 triangles, translation: TLAS only, deformation: 1/2 BLAS refit, material: no AS work");
}

var secondary=SecondMirror(true);
var without=SecondMirror(false);
var secondaryRef=Draw(renderer,secondary,software);
var secondaryHit=Draw(renderer,secondary,hardware);
var secondaryMiss=Draw(renderer,without,hardware);
Compare(secondaryRef,secondaryHit,"Two specular segments");
int patch=Pixel(1,0);
Console.WriteLine($"Second bounce G-R {-ColorBias(secondaryHit,patch):F2}, without target {-ColorBias(secondaryMiss,patch):F2}");
if (ColorBias(secondaryMiss,patch)-ColorBias(secondaryHit,patch)<30) throw new Exception("Second mirror missed target");
Save("second-hit",secondaryHit);
Save("second-miss",secondaryMiss);
var sunny=hardware with { Shadows=true, SunAzimuth=180, SunIntensity=1.5f };
var shadow=SecondMirror(true,true);
var blocked=Draw(renderer,shadow,sunny);
var lit=Draw(renderer,SecondMirror(false,true),sunny);
Compare(Draw(renderer,shadow,sunny with { HardwareRayTracing=false }),blocked,"Mirror shadow");
Console.WriteLine($"Shadow test G-R {-ColorBias(blocked,patch):F2}, without blocker {-ColorBias(lit,patch):F2}");
if (ColorBias(blocked,patch)-ColorBias(lit,patch)<25) throw new Exception("Reflected shadow missing");
Save("shadow",blocked);
Save("sunlit",lit);

static Vertex[] SecondMirror(bool target,bool shadow=false)
{
    List<Vertex> mesh=[];
    void Plane(Vector3 p, Vector3 u,Vector3 v,bool mirror)
    {
        Vertex At(Vector3 x)=>new(x,mirror ? new(.96f) : new(.01f,.84f,.03f),mirror ? 1:0,mirror ? .04f:.85f);
        mesh.AddRange([At(p-u-v),At(p+u-v),At(p+u+v),At(p-u-v),At(p+u+v),At(p-u+v)]);
    }
    Plane(new(0,2,0),new(4.5f,0,0),new(0,1.8f,0),true);
    if (shadow)
    {
        Plane(new(1.5f,2,3),new(.42f,0,0),new(0,.52f,0),false);
        if (target) Plane(new(1.5f,3,2),new(.4f,0,0),new(0,0,.4f),false);
    }
    else
    {
        Plane(new(1.5f,2,3),new(.42f,0,.42f),new(0,.64f,0),true);
        if(target) Plane(new(4.5f,2,3.5f),new(0,0,.8f),new(0,.8f,0),false);
    }
    return mesh.ToArray();
}

if (!off.AsSpan().SequenceEqual(Draw(renderer,scene,hardware with { Reflections=false })))
    throw new Exception("Reflections still visible after disabling");
if (renderer.RaySceneBytes != 0) throw new Exception("Ray allocations retained after disabling");
if (!renderer.SupportsRayQuery)
{
    if (requireHardware) throw new NotSupportedException("Required hardware ray query unavailable");
    Console.WriteLine("SKIP hardware comparison: Vulkan ray query unavailable");
}
Console.WriteLine("PASS visible and off-screen reflections, movement, removal, fallback and toggles");

(byte[] original, byte[] translated) Verify(Renderer target, LightingSettings mode, string name)
{
    var original = Draw(target,scene,mode);
    Save(name,original);
    int builds = target.RaySceneBuildCount;
    bool accelerated = target.UsingHardwareRayTracing;
    if (accelerated && (builds == 0 || target.RaySceneBytes == 0)) throw new Exception("Missing acceleration structures");
    Console.WriteLine($"{name}: AS capacity {target.RaySceneBytes} bytes");
    if (!original.AsSpan().SequenceEqual(Draw(target,scene,mode)))
        throw new Exception($"{name} unstable static reflection");
    if (target.RaySceneBuildCount != builds) throw new Exception("Rebuilt static scene");
    var translated = Draw(target,moved,mode);
    if (accelerated && target.RaySceneBuildCount != builds+1) throw new Exception("Dynamic build missing");
    Save(name+"-moved",translated);
    var removed = Draw(target,empty,mode);
    double r = ColorBias(original,mirrorRed);
    double g = -ColorBias(original,mirrorGreen);
    double shifted = -ColorBias(translated,shiftedGreen);
    Console.WriteLine($"{name}: R-G at red {r:F2}, G-R at green {g:F2}, after move {shifted:F2}");
    if (r < 25 || r-ColorBias(off,mirrorRed) < 20 ||
        g < 25 || g+ColorBias(removed,mirrorGreen) < 20 ||
        shifted < 25 || shifted+ColorBias(original,shiftedGreen) < 20)
        throw new Exception($"{name} missing or misplaced reflection");
    if (Math.Abs(ColorBias(translated,mirrorGreen)-ColorBias(removed,mirrorGreen)) > 2 ||
        Math.Abs(ColorBias(original,shiftedGreen)-ColorBias(removed,shiftedGreen)) > 2)
        throw new Exception($"{name} stale reflection after movement or removal");
    var timings = new List<double>();
    for (int i=0; i<40; i++)
    {
        Draw(target,scene,mode);
        if (i >= 10 && target.GpuMilliseconds is double ms) timings.Add(ms);
    }
    timings.Sort();
    if (timings.Count == 30)
        Console.WriteLine($"{name}: static GPU draw, 10 warmup + 30 samples, mean {timings.Average():F3} ms, P95 {timings[28]:F3} ms");
    return (original,translated);
}

unsafe byte[] Draw(Renderer target, Vertex[] geometry, LightingSettings settings)
{
    target.Lighting = settings;
    var image = new byte[W*H*4];
    fixed (byte* p=image) target.Draw(geometry,camera,6,false,W,H,(nint)p,W*4);
    if (target.ReflectionsActive != settings.Reflections ||
        target.UsingHardwareRayTracing != (settings.Reflections && settings.HardwareRayTracing && target.SupportsRayQuery))
        throw new Exception("Unexpected reflection backend");
    return image;
}

static double ColorBias(byte[] image,int cx)
{
    int sum=0;
    for (int y=H/2-10; y<H/2+10; y++)
    for (int x=cx-10; x<cx+10; x++)
    {
        int p=(y*W+x)*4;
        sum+=image[p+2]-image[p+1];
    }
    return sum/400d;
}

static void Compare(byte[] a,byte[] b,string label)
{
    long total=0;
    int changed=0;
    for (int i=0; i<a.Length; i+=4)
    {
        int delta=0;
        for (int c=0; c<3; c++) delta+=Math.Abs(a[i+c]-b[i+c]);
        total+=delta;
        if (delta>12) changed++;
    }
    double mae=total/(W*H*3d);
    Console.WriteLine($"{label}: RGB MAE {mae:F4}, pixels over 12 summed error {changed}");
    if (mae>.5 || changed>W*H*.005) throw new Exception("Reflection backends diverged");
}

void Save(string name,byte[] image)
{
    if (folder == null) return;
    using var bitmap = new SKBitmap(W,H,SKColorType.Bgra8888,SKAlphaType.Opaque);
    Marshal.Copy(image,0,bitmap.GetPixels(),image.Length);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
    using var stream = new FileStream(Path.Combine(folder,"reflection-"+name+".png"),FileMode.CreateNew);
    data.SaveTo(stream);
}

static Vertex[] Room(float? greenX)
{
    var mesh = new List<Vertex>();
    void Face(Vector3 center,Vector3 u,Vector3 v,Vector3 color,bool mirror=false)
    {
        var n = Vector3.Normalize(Vector3.Cross(u,v));
        Vertex At(Vector3 p) => new(p,color,mirror ? 1 : 0,mirror ? .03f : .8f,n);
        Vertex a=At(center-u-v), b=At(center+u-v), c=At(center+u+v), d=At(center-u+v);
        mesh.AddRange([a,b,c,a,c,d]);
    }
    void Box(Vector3 center,Vector3 radius,Vector3 color)
    {
        var u = Vector3.UnitX*radius.X;
        var v = Vector3.UnitY*radius.Y;
        var w = Vector3.UnitZ*radius.Z;
        Face(center+w,u,v,color);
        Face(center-w,-u,v,color);
        Face(center+u,v,w,color);
        Face(center-u,-v,w,color);
        Face(center+v,w,u,color);
        Face(center-v,-w,u,color);
    }
    void Exhibit(float x,float z,Vector3 color)
    {
        Box(new(x,2,z),new(Half,.76f,Half),color);
        Box(new(x,.59f,z),new(.37f,.59f,.37f),new(.14f,.16f,.19f));
        Box(new(x,1.21f,z),new(.5f,.03f,.5f),new(.84f,.58f,.26f));
    }
    Face(new(0,2,-.12f),new(10,0,0),new(0,5,0),new(.09f,.12f,.17f));
    Face(new(0,2,-.04f),new(4.43f,0,0),new(0,1.81f,0),new(.72f,.47f,.21f));
    Face(new(0,2,0),new(4.37f,0,0),new(0,1.75f,0),new(.96f),true);
    Face(new(0,0,5),new(10,0,0),new(0,0,-5.2f),new(.28f,.32f,.37f));
    Exhibit(RedX,2,new(.96f,.033f,.017f));
    if (greenX is float x) Exhibit(x,4,new(.018f,.9f,.12f));
    return mesh.ToArray();
}
