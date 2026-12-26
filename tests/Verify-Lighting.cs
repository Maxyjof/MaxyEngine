#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using System.Diagnostics;
using Maxy.Rendering;

const int w=960, h=540;
var pixels=new byte[w*h*4];
using var renderer=new Renderer();
Console.WriteLine(renderer.Adapter);
if(!renderer.SupportsRealtimeGI) throw new NotSupportedException("Compute queue required for this test");
var camera=Matrix4x4.CreateLookAt(new(0,5,0),Vector3.Zero,-Vector3.UnitZ)*
    Matrix4x4.CreateOrthographic(4,2.25f,.1f,20);
Vertex[] Scene(float x,Vector3 tint)
{
    var list=new List<Vertex>();
    void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 color)
    {
        foreach(var pos in new[]{a,b,c,a,c,d}) list.Add(new(pos,color));
    }
    Quad(new(-9,0,-9),new(-9,0,9),new(9,0,9),new(9,0,-9),new(.8f));
    // The entire wall is outside the orthographic camera frustum.
    Quad(new(x,0,-5),new(x,4,-5),new(x,4,5),new(x,0,5),tint);
    return list.ToArray();
}
unsafe Vector3 Draw(Vertex[] scene)
{
    fixed(byte* p=pixels) renderer.Draw(scene,camera,5,false,w,h,(nint)p,w*4);
    int offset=((h/2)*w+7*w/8)*4;
    return new(pixels[offset+2],pixels[offset+1],pixels[offset]);
}
var red=Scene(2.2f,new(1.8f,.01f,.01f));
var green=Scene(2.2f,new(1.1f,1,.01f));
var moved=Scene(10,new(1.8f,.01f,.01f));
var basic=new LightingSettings { ScreenGI=false, SunIntensity=0, Ambient=.45f, Fog=0 };
renderer.Lighting=basic;
var baseline=Draw(red);
if(Draw(moved)!=baseline || renderer.ProbeUpdates!=0) throw new Exception("Unexpected indirect contribution");
renderer.Lighting=basic with {RealtimeGI=true};
var near=Draw(red);
if(Draw(red)!=near || renderer.ProbeUpdates!=1) throw new Exception("Static probe cache");
camera.M41+=.002f;
Draw(red);
camera.M41-=.002f;
renderer.Lighting=renderer.Lighting with { Exposure=.8f };
Draw(red);
if(renderer.ProbeUpdates!=1) throw new Exception("View-only edit rebuilt probes");
renderer.Lighting=basic with {RealtimeGI=true};
var recolored=Draw(green);
var far=Draw(moved);
Console.WriteLine($"basic {baseline}, emitter {near}, recolored {recolored}, moved {far}");
if(near.X<far.X+12 || recolored.Y<near.Y+12 || renderer.ProbeUpdates!=3) throw new Exception("Missing bounce");
renderer.Lighting=renderer.Lighting with {SunIntensity=1,Ambient=1};
Draw(red);
if(renderer.ProbeUpdates!=4) throw new Exception("Sun did not refresh");
var occluder=Scene(1.9f,new(.12f));
var closed=Draw([..red,..occluder[6..]]);
var open=Draw(red);
Console.WriteLine($"Wall test: red channel {open.X} open, {closed.X} blocked");
if(closed.X>=open.X-20) throw new Exception("Occluder did not block the emitter");
var matte=Scene(2.2f,new(.95f,.04f,.04f));
var bounced=Draw(matte);
renderer.Lighting=renderer.Lighting with { Bounce=0 };
var occlusionOnly=Draw(matte);
Console.WriteLine($"Matte bounce {bounced}, disabled {occlusionOnly}");
if(bounced.X<=occlusionOnly.X+3 || bounced.X-occlusionOnly.X<=bounced.Y-occlusionOnly.Y)
    throw new Exception("No diffuse red bounce");
renderer.Lighting=renderer.Lighting with { Bounce=1 };
var conductor = matte.Select((v,i) => i < 6 ? v : v with { Metallic = 1 }).ToArray();
var metalBounce = Draw(conductor);
Console.WriteLine($"Metal wall {metalBounce}");
if (metalBounce.X >= bounced.X - 2) throw new Exception("Metal wall retained diffuse bounce");
foreach(var label in new[]{"basic","cached","changed"})
{
    renderer.Lighting=renderer.Lighting with {RealtimeGI=label!="basic"};
    var gpu=new List<double>();
    var elapsed=new List<double>();
    for(int i=0;i<40;i++){
        var start=Stopwatch.GetTimestamp();
        Draw(label=="changed" && i%2==0 ? moved : red);
        if(i<8) continue;
        elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        if(renderer.GpuMilliseconds is double ms) gpu.Add(ms);
    }
    gpu.Sort(); elapsed.Sort();
    Console.WriteLine($"{label} median GPU {(gpu.Count>0?gpu[gpu.Count/2]:double.NaN):F3} ms, Draw {elapsed[16]:F3} ms");
}
Console.WriteLine("PASS offscreen bounce, color, movement, camera and exposure cache, sun invalidation");
