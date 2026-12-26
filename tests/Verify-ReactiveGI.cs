#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// 64 frames exactly wrap the GPU ray pattern. A newly created renderer then uses
// identical rays as the warm one. No voxel bounce, shadows or direct sun in this test.
const int W = 640, H = 360;
var folder = args.Length == 0 ? null : Directory.CreateDirectory(args.Single()).FullName;
var view = Matrix4x4.CreateLookAt(new(0,2.6f,5.5f),new(0,.75f,0),Vector3.UnitY)
    * Matrix4x4.CreatePerspectiveFieldOfView(.94f,W/(float)H,.08f,100);
var lighting = new LightingSettings(RealtimeGI:true, Ambient:.55f, SunIntensity:0, Shadows:false,
    Fog:0, Bounce:0, ScreenGI:true, Denoise:true, ScreenStrength:3);

static Vertex[] Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 color) =>
    [new(a,color),new(b,color),new(c,color),new(a,color),new(c,color),new(d,color)];
static Vertex[] Panel(float x, float z, Vector3 color) =>
    Quad(new(x-3,0,z),new(x+3,0,z),new(x+3,3.8f,z),new(x-3,3.8f,z),color);
var floor = Quad(new(-9,0,-7),new(-9,0,8),new(9,0,8),new(9,0,-7),new(.78f));
Vertex[] Room(bool blocked, Vector3 tint) =>
    [..floor,..Panel(0,0,tint),..Panel(blocked?0:8,.42f,new(.12f))];
var red = Room(false,new(1.4f,.025f,.015f));
var blocked = Room(true,new(1.4f,.025f,.015f));
var white = Room(false,new(1.4f,1.4f,1.4f));

unsafe byte[] Draw(Renderer target, Vertex[] scene)
{
    var image = new byte[W*H*4];
    fixed (byte* p=image) target.Draw(scene,view,6,false,W,H,(nint)p,W*4);
    return image;
}
void Save(string name, byte[] image)
{
    if (folder == null) return;
    using var bitmap = new SKBitmap(W,H,SKColorType.Bgra8888,SKAlphaType.Opaque);
    Marshal.Copy(image,0,bitmap.GetPixels(),image.Length);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
    using var stream = File.Create(Path.Combine(folder,name+".png"));
    data.SaveTo(stream);
}

void Change(string name, Vertex[] start, Vertex[] end, int channel)
{
    using var warm = new Renderer { Lighting=lighting };
    using var cold = new Renderer { Lighting=lighting };
    for(int i=0;i<64;i++) Draw(warm,start);
    var actual = Draw(warm,end);
    var reference = Draw(cold,end);
    if(warm.ScreenHistoryLength!=65 || cold.ScreenHistoryLength!=1)
        throw new Exception("Expected local filtering, no global reset");
    var error = new byte[actual.Length];
    double absolute=0, signed=0;
    int count=0;
    for(int y=0;y<H;y++)
    for(int x=0;x<W;x++)
    {
        int k=(y*W+x)*4;
        int delta=actual[k+channel]-reference[k+channel];
        if(x>=215 && x<425 && y>=256 && y<296)
        {
            absolute+=Math.Abs(delta);
            signed+=delta;
            count++;
        }
        error[k]=error[k+1]=error[k+2]=(byte)Math.Min(255,Math.Abs(delta)*12);
        error[k+3]=255;
    }
    Console.WriteLine($"{warm.Adapter} {name} first-frame MAE {absolute/count:F4}, bias {signed/count:F4}");
    if(absolute/count>0.9)
        throw new Exception(name+" retained stale bounce against the same-phase cold reference");
    Save(name+"-live",actual);
    Save(name+"-cold",reference);
    Save(name+"-difference-x12",error);
}
Change("uncover",blocked,red,2);
Change("cover",red,blocked,2);
Change("flash",red,white,1);
Console.WriteLine("PASS first-frame response to reveal, occlusion and material change");
