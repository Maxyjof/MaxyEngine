#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// dotnet run -c Release --file tests/Verify-ScreenGI.cs -- <optional new output directory>
if (args.Length > 1) throw new ArgumentException("Expected at most one screenshot folder");
var folder = args.Length == 1 ? Directory.CreateDirectory(args[0]).FullName : null;
const int W = 960, H = 540;
using var live = new Renderer();
if (!live.SupportsRealtimeGI) throw new NotSupportedException("Requires Vulkan compute");
Console.WriteLine(live.Adapter);

static Vertex[] Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 color) =>
    [new(a,color),new(b,color),new(c,color),new(a,color),new(c,color),new(d,color)];
static Vertex[] Panel(float x, float z, Vector3 color) =>
    Quad(new(x-3,0,z),new(x+3,0,z),new(x+3,3.8f,z),new(x-3,3.8f,z),color);
var floor = Quad(new(-9,0,-7),new(-9,0,8),new(9,0,8),new(9,0,-7),new(.78f));
var emitter = Panel(0,0,new(1.4f,.025f,.015f));
Vertex[] Room(float blockerX) => [..floor,..emitter,..Panel(blockerX,.42f,new(.12f))];
var open = Room(8);
var closed = Room(0);
static Matrix4x4 Camera(float x) =>
    Matrix4x4.CreateLookAt(new(x,2.6f,5.5f),new(x,.75f,0),Vector3.UnitY) *
    Matrix4x4.CreatePerspectiveFieldOfView(.94f,(float)W/H,.08f,100);
var view = Camera(0);
var lighting = new LightingSettings { RealtimeGI=true, Ambient=.55f, SunIntensity=0, Shadows=false,
    Fog=0, Bounce=.15f, ScreenGI=true, Denoise=true, ScreenStrength=1 };

unsafe byte[] Draw(Renderer target, Matrix4x4 camera, Vertex[] scene, int width = W, int height = H)
{
    var image = new byte[width*height*4];
    fixed (byte* p=image) target.Draw(scene,camera,6,false,width,height,(nint)p,width*4);
    return image;
}
void Save(string name, byte[] image)
{
    if (folder == null) return;
    using var bitmap = new SKBitmap(W,H,SKColorType.Bgra8888,SKAlphaType.Opaque);
    Marshal.Copy(image,0,bitmap.GetPixels(),image.Length);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
    using var stream = new FileStream(Path.Combine(folder,name+".png"),FileMode.CreateNew);
    data.SaveTo(stream);
}

// Fixed floor patch in front of the panel. Neither the emitter nor the moving
// blocker is visible in these pixels. Measure temporal variance per pixel,
// then average the variances, so noise cannot disappear by spatial averaging.
const int Left=320, Top=382, Width=320, Height=62;
static double MeanRed(byte[] image)
{
    double sum=0;
    for(int y=Top;y<Top+Height;y++)
    for(int x=Left;x<Left+Width;x++) sum+=image[(y*W+x)*4+2];
    return sum/(Width*Height);
}
(double mean, double variance) Sample(bool denoise, string name)
{
    live.Lighting=lighting with { Denoise=denoise };
    const int count=32;
    for(int i=0;i<12;i++) Draw(live,view,open);
    var sum=new double[Width*Height];
    var squares=new double[sum.Length];
    for(int i=0;i<count;i++)
    {
        var image=Draw(live,view,open);
        if(i==count-1) Save(name,image);
        int k=0;
        for(int y=Top;y<Top+Height;y++)
        for(int x=Left;x<Left+Width;x++,k++)
        {
            int value=image[(y*W+x)*4+2];
            sum[k]+=value;
            squares[k]+=value*value;
        }
    }
    double variance=0;
    for(int i=0;i<sum.Length;i++) variance+=squares[i]/count-Math.Pow(sum[i]/count,2);
    return (sum.Average()/count,variance/sum.Length);
}

live.Lighting=lighting with { ScreenGI=false };
var baseline=Draw(live,view,open);
Save("screen-base",baseline);
if(live.ScreenHistoryLength!=0) throw new Exception("Disabled screen history");
var raw=Sample(false,"screen-raw");
var filtered=Sample(true,"screen-filtered");
double baseRed=MeanRed(baseline);
Console.WriteLine($"Floor R: base {baseRed:F3}, raw {raw.mean:F3}, filtered {filtered.mean:F3}");
Console.WriteLine($"Temporal R variance over 32 frames: raw {raw.variance:F4}, filtered {filtered.variance:F4}");
if(raw.mean-baseRed<.5 || filtered.mean-baseRed<(raw.mean-baseRed)*.25)
    throw new Exception("Missing screen bounce or filter erased the signal");
if(raw.variance<.05 || filtered.variance>raw.variance*.80 || live.ScreenHistoryLength<2)
    throw new Exception("Static noise reduction or history reuse failed");

// Move the blocker in front of the emitter. Compare a formerly lit patch
// with a renderer that has never seen the emitter uncovered.
using (var cold=new Renderer { Lighting=lighting })
{
    double error=0;
    for(int i=0;i<12;i++)
    {
        var moved=Draw(live,view,closed);
        var reference=Draw(cold,view,closed);
        if(i>=8) error+=Math.Abs(MeanRed(moved)-MeanRed(reference))*.25;
        if(i==11)
        {
            Save("screen-blocked",moved);
            double change=filtered.mean-MeanRed(moved);
            Console.WriteLine($"Blocking panel: R drop {change:F3}, final four-frame residual {error:F3}");
            if(change<.5 || error>Math.Max(1.0,change*.1))
                throw new Exception("Insufficient occlusion or persistent history after motion");
        }
    }
}

// A continuous camera move should keep history. A cut and an odd-sized
// render target must start new histories, including the final half-res tile.
Draw(live,Camera(.01f),closed);
if(live.ScreenHistoryLength<2) throw new Exception("Continuous camera move cleared history");
var cut=Draw(live,Camera(90),closed);
if(live.ScreenHistoryLength!=1) throw new Exception("Camera cut kept stale history");
using (var cold=new Renderer { Lighting=lighting })
{
    if(!cut.AsSpan().SequenceEqual(Draw(cold,Camera(90),closed)))
        throw new Exception("Cut to empty sky differs from fresh renderer");
}
// Return to a visible emitter, not just empty sky. History must restart at the same jitter phase.
var returned=Draw(live,view,open);
using (var cold=new Renderer { Lighting=lighting })
{
    if(live.ScreenHistoryLength!=1 || !returned.AsSpan().SequenceEqual(Draw(cold,view,open)))
        throw new Exception("Visible surface after cut differs from cold start");
}
Draw(live,view,open);
var odd=Draw(live,view,open,W-1,H-1);
using (var cold=new Renderer { Lighting=lighting })
{
    if(!odd.AsSpan().SequenceEqual(Draw(cold,view,open,W-1,H-1)))
        throw new Exception("Odd-sized history retained stale data");
}
if(live.ScreenHistoryLength!=1 || odd[^1]!=255) throw new Exception("Resize left stale history or missing edge pixels");

// Neither strength control should disable the other lighting path.
live.Lighting=lighting with { Bounce=0, ScreenStrength=1 };
double screenOnly=MeanRed(Draw(live,view,open));
live.Lighting=lighting with { Bounce=0, ScreenStrength=0 };
double neither=MeanRed(Draw(live,view,open));
if(screenOnly<=neither+1 || live.ScreenHistoryLength!=0) throw new Exception("Coupled GI strengths");
live.Lighting=lighting with { ScreenStrength=0 };
if(!baseline.AsSpan().SequenceEqual(Draw(live,view,open))) throw new Exception("Strength zero did not preserve probes");

// Perspective looking straight down. At floor height the rightmost visible
// X is 1.90 m. Every point on the luminous wall is outside the frustum.
var top=Matrix4x4.CreateLookAt(new(0,4,0),Vector3.Zero,-Vector3.UnitZ) *
    Matrix4x4.CreatePerspectiveFieldOfView(.52f,(float)W/H,.08f,40);
var side=Quad(new(2.3f,0,-5),new(2.3f,4,-5),new(2.3f,4,5),new(2.3f,0,5),new(1.4f,.01f,.01f));
live.Lighting=lighting with { Bounce=1 };
double unlit=MeanRed(Draw(live,top,floor));
var lit=Draw(live,top,[..floor,..side]);
Save("screen-offscreen",lit);
double gain=MeanRed(lit)-unlit;
Console.WriteLine($"Off-screen wall: R gain {gain:F2}");
if(gain<8) throw new Exception("Lost off-screen voxel contribution");
live.Lighting=lighting with { RealtimeGI=false };
Draw(live,top,floor);
if(live.ScreenHistoryLength!=0) throw new Exception("Lightweight mode did not discard history");
Console.WriteLine("PASS screen GI, temporal variance, occlusion, camera cut, resize and voxel fallback");
