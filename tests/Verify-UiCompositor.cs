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

Renderer.UiLayer Red(Matrix4x4 pose) => new(pose, new(2), 1, 1, false, new byte[] {0,0,255,255});
var blue = new Renderer.UiLayer(front, new(2), 1, 1, false, new byte[] {255,0,0,255});
var near = Red(Matrix4x4.CreateTranslation(0,0,.5f));
gpu.SetUiSurfaces([near, blue]);
Draw();
Check(gpu.UiSurfaceAt(right) == 0 && image[64*size+76] == 0xffff0000, "nearest wins over submission order");
gpu.SetUiSurfaces([blue, near with { Pixels = new byte[] {0,0,128,128} }]);
Draw();
Check(gpu.UiSurfaceAt(right) == 1 && image[64*size+76] == 0xff80007f, "translucent blend and nearest owner");
gpu.SetUiSurfaces([blue, near with { Pixels = new byte[4] }]);
Draw();
Check(gpu.UiSurfaceAt(right) == 0 && image[64*size+76] == 0xff0000ff, "transparent region passes input through");
var tilted = Red(Matrix4x4.CreateRotationY(.55f) * Matrix4x4.CreateTranslation(.5f,0,0));
gpu.SetUiSurfaces([blue, tilted]);
Draw();
Check(gpu.UiSurfaceAt(new(.55f,.5f)) == 1 && gpu.UiSurfaceAt(new(.7f,.5f)) == 0, "crossing planes");
gpu.SetUiSurfaces([blue, Red(front)]);
Draw();
Check(gpu.UiSurfaceAt(right) == 1, "coplanar last wins");
gpu.SetUiSurfaces([blue]);
Draw();
Check(gpu.UiSurfaceAt(right) == 0 && image[64*size+76] == 0xff0000ff, "removed layer disappears");
