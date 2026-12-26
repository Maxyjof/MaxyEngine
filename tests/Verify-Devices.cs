#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System.Numerics;
using Maxy.Rendering;

// dotnet run -c Release --file tests/Verify-Devices.cs -- Intel NVIDIA
const string missing = "Maxy-Nonexistent-Adapter-f66b66";
try
{
    using var unexpected = new Renderer(true, missing);
    throw new Exception($"Invalid selection silently fell back to {unexpected.Adapter}");
}
catch (NotSupportedException error) when (error.Message.Contains(missing))
{
    Console.WriteLine($"PASS rejected unavailable device. {error.Message}");
}

using (var renderer = new Renderer())
    Verify(renderer, Environment.GetEnvironmentVariable("MAXY_VULKAN_DEVICE")?.Trim() ?? "");
foreach (string name in args)
{
    using var renderer = new Renderer(true, name);
    Verify(renderer, name.Trim());
}

static unsafe void Verify(Renderer renderer, string filter)
{
    if (!renderer.Adapter.Contains(filter, StringComparison.OrdinalIgnoreCase))
        throw new Exception($"Selected {renderer.Adapter} despite filter '{filter}'");
    const int width = 320, height = 180;
    var camera = Matrix4x4.CreateLookAt(new(0,5,0), Vector3.Zero, -Vector3.UnitZ) *
                 Matrix4x4.CreateOrthographic(4,2.25f,.1f,20);
    renderer.Lighting = new LightingSettings(Sky:false, Shadows:false, SunIntensity:0, Ambient:.8f, Fog:0);
    var image = new byte[width * height * 4];
    Vector3 Probe(Vector3 color)
    {
        Vertex[] triangle = [new(new(-2,0,1),color),new(new(2,0,1),color),new(new(0,0,-1),color)];
        fixed (byte* pixels = image)
            renderer.Draw(triangle,camera,5,false,width,height,(nint)pixels,width*4);
        const int offset = ((height / 2) * width + width / 2) * 4;
        return new(image[offset + 2], image[offset + 1], image[offset]);
    }
    var red = Probe(Vector3.UnitX);
    var green = Probe(Vector3.UnitY);
    if (red.X < green.X + 40 || green.Y < red.Y + 40)
        throw new Exception($"Stale or blank Vulkan output from {renderer.Adapter}. Red {red}, green {green}");
    Console.WriteLine($"PASS '{filter}' -> {renderer.Adapter}, GI {renderer.SupportsRealtimeGI}, " +
        $"ray query {renderer.SupportsRayQuery}, readback red {red}, green {green}");
}
