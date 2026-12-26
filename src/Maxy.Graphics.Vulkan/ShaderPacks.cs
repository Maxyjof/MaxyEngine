namespace Maxy.Rendering;

/// <summary>File names relative to the exported game's Shaders directory.</summary>
public static class ShaderPacks
{
    public static IReadOnlyList<string> RealtimeGI { get; } = ["probe.comp.spv"];
    public static IReadOnlyList<string> ScreenGI { get; } = ["screen.comp.spv", "denoise.comp.spv", "compose.comp.spv"];
    public static IReadOnlyList<string> VirtualGeometry { get; } = ["geometry.comp.spv"];
    public static IReadOnlyList<string> HardwareReflections { get; } = ["hardware.frag.spv"];
    public static IReadOnlyList<string> SoftwareReflections { get; } = ["software.frag.spv"];

#if MAXY_EXTERNAL_SHADERS
    private static string PathFor(string file) => Path.Combine(AppContext.BaseDirectory, "Shaders", file);
#endif

    internal static bool Installed(IReadOnlyList<string> pack)
    {
#if MAXY_EXTERNAL_SHADERS
        return pack.All(file => File.Exists(PathFor(file)));
#else
        return true;
#endif
    }

    internal static Stream Open(string name)
    {
        var file = name + ".spv";
        var stream = typeof(Renderer).Assembly.GetManifestResourceStream("Maxy.Graphics.Vulkan.Shaders." + file);
        if (stream != null) return stream;
#if MAXY_EXTERNAL_SHADERS
        if (RealtimeGI.Contains(file) || ScreenGI.Contains(file) || VirtualGeometry.Contains(file) ||
            HardwareReflections.Contains(file) || SoftwareReflections.Contains(file))
            return File.OpenRead(PathFor(file));
#endif
        throw new FileNotFoundException(file);
    }
}

public sealed unsafe partial class Renderer
{
    // An export is immutable while running. Probe the file system only once per renderer.
    private readonly bool hasProbeShader = ShaderPacks.Installed(ShaderPacks.RealtimeGI);
    private readonly bool hasScreenShaders = ShaderPacks.Installed(ShaderPacks.ScreenGI);
    private readonly bool hasGeometryShader = ShaderPacks.Installed(ShaderPacks.VirtualGeometry);
    private readonly bool hasHardwareShader = ShaderPacks.Installed(ShaderPacks.HardwareReflections);
    private readonly bool hasSoftwareShader = ShaderPacks.Installed(ShaderPacks.SoftwareReflections);
}
