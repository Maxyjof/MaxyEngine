using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    private Pipeline skyPipeline, probePipeline;
    private HostBuffer fallback, voxels, probes;
    private Vertex[] lastMesh = [];
    private LightingSettings? lastLighting;
    private const int CellCount = 128 * 64 * 128;
    public const int ProbeCount = 32 * 16 * 32;
    private uint[]? occupancy, nextOccupancy, dirtyIndices;
    public int LastUpdatedProbes { get; private set; }
    public int LastVoxelBytes { get; private set; }
    public LightingSettings Lighting { get; set; } = new();
    public bool SupportsRealtimeGI => supportsCompute;
    public long ProbeUpdates { get; private set; }

    private void BindStorage(HostBuffer grid, HostBuffer field)
    {
        var info = stackalloc DescriptorBufferInfo[2];
        info[0] = new(grid.Handle, 0, grid.Size);
        info[1] = new(field.Handle, 0, field.Size);
        var writes = stackalloc WriteDescriptorSet[2];
        for (uint i = 0; i < 2; i++)
            writes[i] = new()
            {
                SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 2 + i,
                DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = info + i
            };
        vk.UpdateDescriptorSets(device, 2, writes, 0, null);
    }

    private void EnsureProbes()
    {
        if (probePipeline.Handle != 0) return;
        var module = Shader("probe.comp");
        try
        {
            if (voxels.Handle.Handle == 0) voxels = NewBuffer((CellCount + ProbeCount + 1)*4, BufferUsageFlags.StorageBufferBit);
            if (probes.Handle.Handle == 0) probes = NewBuffer(32*16*32*64, BufferUsageFlags.StorageBufferBit, true);
            BindStorage(voxels, probes);
            fixed (byte* main = "main\0"u8)
            {
                ComputePipelineCreateInfo ci = new()
                {
                    SType = StructureType.ComputePipelineCreateInfo, Layout = layout,
                    Stage = new() { SType = StructureType.PipelineShaderStageCreateInfo,
                        Stage = ShaderStageFlags.ComputeBit, Module = module, PName = main }
                };
                Check(vk.CreateComputePipelines(device, default, 1, in ci, null, out var pipeline));
                probePipeline = pipeline;
            }
        }
        finally { vk.DestroyShaderModule(device, module, null); }
    }

    private bool PrepareEnvironment(ReadOnlySpan<Vertex> mesh, Matrix4x4 camera, bool preview)
    {
        var l = Lighting;
        l.Validate();
        bool active = l.RealtimeGI && supportsCompute && !preview;
        float a = l.SunAzimuth * MathF.PI / 180, e = l.SunElevation * MathF.PI / 180;
        var sun = new Vector3(MathF.Sin(a)*MathF.Cos(e), MathF.Sin(e), MathF.Cos(a)*MathF.Cos(e));
        var u = (Vector4*)uniforms.Address;
        *(Matrix4x4*)(u + 4) = Matrix4x4.CreateLookAt(sun * 26, default, Vector3.UnitY)
            * Matrix4x4.CreateOrthographic(28, 28, .1f, 60);
        Matrix4x4.Invert(camera, out var inverse);
        *(Matrix4x4*)(u + 9) = inverse;
        u[13] = new(sun, l.SunIntensity);
        u[14] = new(l.Ambient, l.Bounce, l.Fog, l.Exposure);
        u[15] = new(l.SkyPreset, l.Shadows ? 1 : 0, active ? 1 : 0, l.Sky ? 1 : 0);
        u[16] = l.SkyPreset switch
        {
            1 => new(1f, .61f, .34f, 0),
            2 => new(.55f, .58f, .64f, 0),
            _ => new(1, .89f, .75f, 0)
        };
        LastUpdatedProbes = LastVoxelBytes = 0;
        if (!active) return false;
        // Cache geometry independently of camera movement. Never read back the GPU field.
        bool changed = lastLighting == null || !MemoryMarshal.AsBytes(mesh).SequenceEqual(MemoryMarshal.AsBytes(lastMesh.AsSpan()));
        bool sameLight = lastLighting is { } prior &&
            prior.SunElevation == l.SunElevation && prior.SunAzimuth == l.SunAzimuth &&
            prior.SunIntensity == l.SunIntensity && prior.Shadows == l.Shadows &&
            prior.Ambient == l.Ambient && prior.SkyPreset == l.SkyPreset;
        if (!changed && sameLight) return false;
        EnsureProbes();
        var mapped = new Span<uint>(voxels.Address, CellCount + ProbeCount + 1);
        LastUpdatedProbes = ProbeCount;
        if (changed)
        {
            nextOccupancy ??= new uint[CellCount];
            Voxelizer.Fill(mesh, nextOccupancy);
            if (sameLight)
            {
                dirtyIndices ??= new uint[ProbeCount];
                LastUpdatedProbes = ProbeChanges.Collect(occupancy!, nextOccupancy, sun,
                    l.Shadows && l.SunIntensity > 0, dirtyIndices, mapped, out var bytes);
                LastVoxelBytes = bytes;
                if (LastUpdatedProbes is > 0 and < ProbeCount)
                    dirtyIndices.AsSpan(0, LastUpdatedProbes).CopyTo(mapped[(CellCount + 1)..]);
            }
            else
            {
                nextOccupancy.AsSpan().CopyTo(mapped);
                LastVoxelBytes = CellCount * sizeof(uint);
            }
            (occupancy, nextOccupancy) = (nextOccupancy, occupancy);
            if (lastMesh.Length != mesh.Length) lastMesh = new Vertex[mesh.Length];
            mesh.CopyTo(lastMesh);
        }
        lastLighting = l;
        mapped[CellCount] = (uint)LastUpdatedProbes;
        return LastUpdatedProbes != 0;
    }

    private void TraceProbes()
    {
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, probePipeline);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, layout, 0, 1, in set, 0, null);
        vk.CmdDispatch(cmd, (uint)(LastUpdatedProbes + 63) / 64, 1, 1);
        MemoryBarrier barrier = new()
        {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit,
            DstAccessMask = AccessFlags.ShaderReadBit
        };
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.FragmentShaderBit,
            0, 1, &barrier, 0, null, 0, null);
        ProbeUpdates++;
    }
}
