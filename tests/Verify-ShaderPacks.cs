#:project ../src/Maxy.Graphics.Vulkan/Maxy.Graphics.Vulkan.csproj
#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using Maxy.Rendering;
using System.Numerics;

// From the repository root, use an isolated output so the test cannot affect Studio:
// dotnet run -c Release --file tests/Verify-ShaderPacks.cs -p:MaxyExternalShaders=true --artifacts-path work/shaderpack-test
var packs = new[] { ShaderPacks.RealtimeGI, ShaderPacks.ScreenGI, ShaderPacks.VirtualGeometry,
                    ShaderPacks.HardwareReflections, ShaderPacks.SoftwareReflections };
var resources = typeof(Renderer).Assembly.GetManifestResourceNames();
foreach (var file in packs.SelectMany(p => p))
    if (resources.Any(x => x.EndsWith("." + file, StringComparison.Ordinal)))
        throw new Exception($"Found embedded optional shader {file}. Build with -p:MaxyExternalShaders=true.");
if (!resources.Any(x => x.EndsWith(".world.frag.spv", StringComparison.Ordinal)))
    throw new Exception("Missing base shaders");
var folder = Path.Combine(AppContext.BaseDirectory, "Shaders");
if (Directory.Exists(folder)) throw new Exception($"Select a clean artifacts directory. Already present: {folder}");
Directory.CreateDirectory(folder);
try
{
    Probe("base", []);
    Probe("geometry", [2]);
    Probe("probe only", [0]);
    Probe("probe and screen", [0, 1]);
    Probe("orphan screen", [1]);
    Probe("incomplete screen", [0, 1], omit: "denoise.comp.spv");
    Probe("software only", [4]);
    Probe("hardware only", [3]);
    Probe("hardware only, no device support", [3], noRay: true);
    Probe("software fallback", [3, 4], noRay: true);
    Probe("all", [0, 1, 2, 3, 4]);
}
finally { Directory.Delete(folder); }

unsafe void Probe(string label, int[] selected, string? omit = null, bool noRay = false)
{
    var installed = new List<string>();
    try
    {
        foreach (var name in selected.SelectMany(i => packs[i]).Where(n => n != omit))
        {
            var path = Path.Combine(folder, name);
            File.Copy(Path.Combine("src", "Maxy.Graphics.Vulkan", "Shaders", name), path);
            installed.Add(path);
        }
        using var renderer = new Renderer(!noRay);
        renderer.Lighting = new(RealtimeGI: true, ScreenGI: true, VirtualGeometry: true, Reflections: true,
                                HardwareRayTracing: true, Shadows: false);
        Vertex[] mesh = [new(new(-2,0,1),Vector3.UnitX), new(new(2,0,1),Vector3.UnitX), new(new(0,0,-1),Vector3.UnitX)];
        var camera = Matrix4x4.CreateLookAt(new(0,5,0), Vector3.Zero, -Vector3.UnitZ) *
                     Matrix4x4.CreateOrthographic(4, 2.25f, .1f, 20);
        const int w = 320, h = 180;
        var buffer = new byte[w*h*4];
        fixed (byte* p = buffer)
            renderer.Draw(mesh, camera, 5, false, w, h, (nint)p, w*4);
        int center = ((h/2)*w+w/2)*4;
        bool hardware = selected.Contains(3) && !noRay && renderer.SupportsRayQuery;
        if (buffer[center+2] <= buffer[center] ||
            renderer.Geometry.Active != selected.Contains(2) ||
            (renderer.LastUpdatedProbes > 0) != selected.Contains(0) ||
            (renderer.ScreenHistoryLength > 0) != (selected.Contains(0) && selected.Contains(1) && omit == null) ||
            renderer.UsingHardwareRayTracing != hardware ||
            renderer.ReflectionsActive != (hardware || selected.Contains(4)))
            throw new Exception($"Unexpected feature state for {label} on {renderer.Adapter}.");
        Console.WriteLine($"PASS {renderer.Adapter} {label}, GI={renderer.LastUpdatedProbes}, screen={renderer.ScreenHistoryLength}, " +
            $"geometry={renderer.Geometry.Active}, reflections={renderer.ReflectionsActive}, hardware={renderer.UsingHardwareRayTracing}");
    }
    finally { foreach (var file in installed) File.Delete(file); }
}
