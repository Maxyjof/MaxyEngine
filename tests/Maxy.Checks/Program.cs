using CubeRun;
using Maxy.Physics3D;
using System.Numerics;

var scene = Scene.Load(Path.Combine(AppContext.BaseDirectory,"Main.scene"));
using var physics = new PhysicsHost();
for (int iteration=0;iteration<20;iteration++)
{
    using var run = new Run(physics,scene);
    void Go(float x,float z)
    {
        for (int i=0;i<300;i++)
        {
            var d=new Vector2(x,z)-run.Position;
            if (run.Won || d.Length()<.06f) return;
            run.Advance(Vector2.Normalize(d));
        }
        throw new Exception($"Blocked at {run.Position} on way to {x},{z}");
    }
    Go(-5,4);Go(5,4);Go(5,3);
    if(run.Won || run.Collected.Count!=0)throw new Exception("Early exit");
    Go(5,4); Go(-5,4); Go(-5,-3); Go(0,-3); Go(0,2);
    Go(0,-3); Go(4,-3); Go(5,-3); Go(5,3);
    if(!run.Won)throw new Exception("Exit failed");
}
using var collision=new Run(physics,scene);
for(int i=0;i<36;i++) collision.Advance(-Vector2.UnitY);
for(int i=0;i<120;i++) collision.Advance(Vector2.UnitX);
if(collision.Position.X is > -3.35f or < -3.55f) throw new Exception("Collision failed");
Console.WriteLine($"PASS 20 restarts / locked exit / victory / Jolt collision at {collision.Position}");

string file = Path.Combine(Path.GetTempPath(), $"maxy-{Guid.NewGuid():N}.scene");
try
{
    var changed=scene with {Speed=7};
    changed.Save(file);
    var loaded=Scene.Load(file);
    if(loaded.Speed!=7 || !loaded.Items.SequenceEqual(scene.Items))throw new Exception("Scene roundtrip");
    var items=loaded.Items.ToArray();
    items[0]=items[0] with {X=items[1].X,Z=items[1].Z};
    try{(loaded with {Items=items}).Save(file);throw new Exception("Overlap accepted");}
    catch(InvalidDataException){}
    if(!Scene.Load(file).Items.SequenceEqual(scene.Items))throw new Exception("Invalid save overwrote file");
    Console.WriteLine("PASS scene save / reload / reject overlap");
}
finally { File.Delete(file); }
