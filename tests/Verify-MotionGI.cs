#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:package SkiaSharp@3.119.4
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Runtime.InteropServices;
using Maxy.Rendering;
using SkiaSharp;

// Probe the actual filtered history on GPU. Replacing the same surface with a new GUID makes
// depth and normal tests insufficient to reject a replacement at the same pose.
const int W = 961, H = 541;
using var renderer = new Renderer
{
    Lighting = new(RealtimeGI:true, Sky:false, Shadows:false, Ambient:.6f, Fog:0),
    ShowMotionHistory = true
};
Console.WriteLine(renderer.Adapter);
var folder = args.Length == 0 ? null : Directory.CreateDirectory(args.Single()).FullName;
var view = Matrix4x4.CreateLookAt(new(0,0,5),default,Vector3.UnitY)
    * Matrix4x4.CreatePerspectiveFieldOfView(.94f,W/(float)H,.08f,100);
var mesh = new MotionMesh();
var blue = Guid.NewGuid();
var gold = Guid.NewGuid();

void Quad(Matrix4x4 matrix, Vector3 color, Guid id)
{
    var start = mesh.Count;
    foreach(var p in new Vector3[]{new(-1,-1,0),new(1,-1,0),new(1,1,0),new(-1,-1,0),new(1,1,0),new(-1,1,0)})
        mesh.Add(new Vertex(Vector3.Transform(p,matrix),color));
    if(id != Guid.Empty) mesh.Objects.Add(new(id,start,6,matrix));
}

unsafe byte[] Draw(float x, float angle, Guid id, bool reorder = false, string? name = null)
{
    mesh.BeginFrame();
    Quad(Matrix4x4.CreateScale(5)*Matrix4x4.CreateTranslation(0,0,-.7f),new(.2f),Guid.Empty);
    var pose = Matrix4x4.CreateScale(.64f,.9f,1)*Matrix4x4.CreateRotationY(angle)*Matrix4x4.CreateTranslation(x,0,0);
    if(!reorder) Quad(pose,new(.1f,.55f,.95f),id);
    Quad(Matrix4x4.CreateScale(.45f)*Matrix4x4.CreateTranslation(0,0,0),new(.99f,.53f,.03f),gold);
    if(reorder) Quad(pose,new(.1f,.55f,.95f),id);
    var image = new byte[W*H*4];
    fixed(byte* p = image)
        renderer.Draw(CollectionsMarshal.AsSpan(mesh),MotionMesh.Ranges(mesh),view,5,true,W,H,(nint)p,W*4);
    if (name != null && folder != null)
    {
        using var bitmap = new SKBitmap(W,H,SKColorType.Bgra8888,SKAlphaType.Opaque);
        Marshal.Copy(image,0,bitmap.GetPixels(),image.Length);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
        using var stream = new FileStream(Path.Combine(folder,name+".png"),FileMode.Create);
        data.SaveTo(stream);
    }
    for(int i=3;i<image.Length;i+=4)
        if(image[i]!=255) throw new Exception("Motion slot escaped into display alpha");
    return image;
}

static int Green(byte[] pixels,int x)
{
    int count=0;
    for(int y=H/2-30;y<H/2+30;y++)
        for(int i=x-30;i<x+30;i++)
            if(pixels[(y*W+i)*4+1]>200) count++;
    return count;
}

for(int i=0;i<9;i++) Draw(-2,0,blue);
var moved=Draw(2,.37f,blue,true,"tracked");
int reused=Green(moved,694), old=Green(moved,266), stationary=Green(moved,W/2);
Console.WriteLine($"Pixels with >6 history samples after 4 m move, rotation and reorder: moved={reused}/3600 vacated={old} static={stationary}");
if(reused<3300 || old!=0 || stationary<3300 || renderer.MovingObjectCount!=1)
    throw new Exception("Object motion or identity tracking failed");
var replacement=Draw(2,.37f,Guid.NewGuid(),true,"replacement");
if (Green(replacement,694)!=0 || Green(replacement,W/2)<3300 || renderer.MovingObjectCount!=0)
    throw new Exception("Replacement retained a stale history");
Console.WriteLine("PASS new identity rejects old history on identical surface");
renderer.ShowMotionHistory=false;
Draw(2,.37f,blue,true,"scene");
renderer.Lighting=renderer.Lighting with {RealtimeGI=false};
Draw(2,.37f,blue);
if(renderer.MotionObjectCount!=0 || renderer.ScreenHistoryLength!=0) throw new Exception("Disabled mode retained history");
Console.WriteLine("PASS opaque alpha, odd extent, grid overlay, disabled mode");
