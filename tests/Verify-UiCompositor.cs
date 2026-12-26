#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using Maxy.Rendering;
using System.Numerics;

using var gpu = new Renderer();
Console.WriteLine(gpu.Adapter);
const int size = 128;
var image = new uint[size * size];
var projection = Matrix4x4.CreateLookAt(new(0,0,4), Vector3.Zero, Vector3.UnitY)
    * Matrix4x4.CreateOrthographic(4,4,.1f,10);
Vertex V(float x, float y) => new(new(x,y,1), Vector3.One, Normal: Vector3.UnitZ);
Vertex[] wall = [V(-2,-2),V(0,-2),V(0,2),V(-2,-2),V(0,2),V(-2,2)];
unsafe void Draw()
{
    fixed (uint* ptr = image) gpu.Draw(wall, projection, 4, false, size, size, (nint)ptr, size * 4);
}
void Check(bool ok, string label)
{
    if (!ok) throw new Exception(label);
    Console.WriteLine("PASS " + label);
}
var front = Matrix4x4.Identity;
var back = Matrix4x4.CreateRotationY(MathF.PI);
var left = new Vector2(.4f,.5f);
var right = new Vector2(.6f,.5f);
Draw();
uint behind = image[64*size+51];
gpu.SetUiSurface(front, new(2), [0,0,255,255], 1,1);
Draw();
Check(!gpu.UiVisibleAt(left) && image[64*size+51] == behind, "wall blocks render and input");
Check(gpu.UiVisibleAt(right) && image[64*size+76] == 0xffff0000, "visible BGRA and input");
Check(!gpu.UiVisibleAt(new(.9f,.5f)), "outside panel");
gpu.SetUiSurfacePose(back, new(2));
Draw();
Check(!gpu.UiVisibleAt(right), "back face");
gpu.SetUiSurfacePose(back, new(2), true);
Draw();
Check(gpu.UiVisibleAt(right) && !gpu.UiVisibleAt(left), "double sided depth");
gpu.SetUiSurface(front, new(2), [0,0,0,0], 1,1);
Draw();
Check(!gpu.UiVisibleAt(right), "transparent area");
gpu.ClearUiSurface();
Draw();
Check(!gpu.UiVisibleAt(right), "cleared");
