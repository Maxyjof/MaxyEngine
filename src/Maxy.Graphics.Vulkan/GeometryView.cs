using Silk.NET.Vulkan;

namespace Maxy.Rendering;

/// <summary>Primary pass diagnostic, independent of project lighting and always off for thumbnails.</summary>
public enum GeometryView { Shaded, Triangles, Meshlets, Levels, Wireframe, Normals }

public sealed unsafe partial class Renderer
{
    public GeometryView GeometryView { get; set; }
    private Pipeline inspectionPipeline;
    private HostBuffer inspectionTags;
    private bool inspecting;

    // A single uint per packed vertex. Keep tags parallel to both possible draws:
    // GPU feedback from the preceding frame cannot predict which cut is drawn now.
    // Bits 9..30 = cluster, 7..8 = actual level, 0..6 = local triangle origin.
    private void TagCut(int cluster, int level, int offset, int count)
    {
        uint tag = ((uint)cluster << 9) | ((uint)level << 7) | ((uint)(-(offset / 3)) & 127);
        new Span<uint>((uint*)inspectionTags.Address + offset, count).Fill(tag);
    }

    private void PrepareInspection()
    {
        if (!inspecting) return;
        if (inspectionPipeline.Handle == 0)
            inspectionPipeline = NewPipeline(false, world: "inspect.frag", inspect: true);
        // Last two words of the std140 motion header, unused by production shading.
        int* header = (int*)((byte*)uniforms.Address + 384);
        header[2] = (int)GeometryView;
        header[3] = Geometry.Active ? 1 : 0;
    }

    private void BindInspection()
    {
        // In direct mode the shader derives IDs directly from gl_VertexIndex.
        // Alias the existing vertex stream for the unused uint input, no tag allocation.
        var tags = Geometry.Active ? inspectionTags : vertices;
        if (tags.Size == 0) return;
        ulong offset = 0;
        vk.CmdBindVertexBuffers(cmd, 1, 1, in tags.Handle, in offset);
    }
}
