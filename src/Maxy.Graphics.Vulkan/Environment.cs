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
    // Per-level layout shared with probe.comp and world.frag.
    private const int LevelWords = CellCount + 1 + ProbeCount * 2;
    private readonly uint[]?[] occupancy = new uint[2][];
    private uint[]? nextOccupancy, dirtyIndices;
    private int[]? distances;
    private Vector3 lastCenter;
    private bool lastAcceleration;
    public Vector3 GiFocus { get; set; }
    public bool UseDistanceField { get; set; } = true;
    public int LastFarUpdatedProbes { get; private set; }
    public int LastFarVoxelBytes { get; private set; }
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
            if (voxels.Handle.Handle == 0) voxels = NewBuffer(LevelWords * 2 * 4, BufferUsageFlags.StorageBufferBit);
            if (probes.Handle.Handle == 0) probes = NewBuffer(ProbeCount * 2 * 64, BufferUsageFlags.StorageBufferBit, true);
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
        LastUpdatedProbes = LastVoxelBytes = LastFarUpdatedProbes = LastFarVoxelBytes = 0;
        if (!active) return false;
        // Snapping to a far-probe cell keeps both lattices world-aligned.
        if (!float.IsFinite(GiFocus.X) || !float.IsFinite(GiFocus.Y) || !float.IsFinite(GiFocus.Z))
            throw new InvalidDataException("GI 焦点必须是有限坐标。");
        Vector3 center = Vector3.Round(GiFocus * .25f) * 4 + new Vector3(0, 4, 0);
        u[17] = new(center, UseDistanceField ? 1 : 0);
        u[18] = new(GiFocus + new Vector3(0, 4, 0), 0);
        bool shifted = center != lastCenter;
        bool changed = lastLighting == null || !MemoryMarshal.AsBytes(mesh).SequenceEqual(MemoryMarshal.AsBytes(lastMesh.AsSpan()));
        bool sameLight = !shifted && UseDistanceField == lastAcceleration && lastLighting is { } prior &&
            prior.SunElevation == l.SunElevation && prior.SunAzimuth == l.SunAzimuth &&
            prior.SunIntensity == l.SunIntensity && prior.Shadows == l.Shadows &&
            prior.Ambient == l.Ambient && prior.SkyPreset == l.SkyPreset;
        if (!changed && sameLight) return false;
        EnsureProbes();
        LastUpdatedProbes = PrepareLevel(0, mesh, center, sun, changed || shifted, sameLight, out int nearBytes);
        LastFarUpdatedProbes = PrepareLevel(1, mesh, center, sun, changed || shifted, sameLight, out int farBytes);
        LastVoxelBytes = nearBytes;
        LastFarVoxelBytes = farBytes;
        if (changed)
        {
            if (lastMesh.Length != mesh.Length) lastMesh = new Vertex[mesh.Length];
            mesh.CopyTo(lastMesh);
        }
        lastLighting = l;
        lastCenter = center;
        lastAcceleration = UseDistanceField;
        return LastUpdatedProbes != 0 || LastFarUpdatedProbes != 0;
    }

    private int PrepareLevel(int level, ReadOnlySpan<Vertex> mesh, Vector3 center, Vector3 sun,
        bool changed, bool sameLight, out int bytes)
    {
        var mapped = new Span<uint>((uint*)voxels.Address + level * LevelWords, LevelWords);
        int count = ProbeCount;
        bytes = 0;
        if (changed)
        {
            nextOccupancy ??= new uint[CellCount];
            Voxelizer.Fill(mesh, nextOccupancy, center, level == 0 ? 1 : 4);
            if (sameLight)
            {
                dirtyIndices ??= new uint[ProbeCount];
                count = ProbeChanges.Collect(occupancy[level]!, nextOccupancy, sun,
                    Lighting.Shadows && Lighting.SunIntensity > 0, dirtyIndices, mapped, out bytes);
                if (count is > 0 and < ProbeCount)
                    dirtyIndices.AsSpan(0, count).CopyTo(mapped[(CellCount + 1)..]);
            }
            else
            {
                nextOccupancy.AsSpan().CopyTo(mapped);
                bytes = CellCount * sizeof(uint);
            }
            if (count != 0)
            {
                distances ??= new int[ProbeCount];
                BlockDistance.Build(nextOccupancy, distances);
                distances.AsSpan().CopyTo(MemoryMarshal.Cast<uint, int>(mapped[(CellCount + 1 + ProbeCount)..]));
            }
            (occupancy[level], nextOccupancy) = (nextOccupancy, occupancy[level]);
        }
        mapped[CellCount] = (uint)count;
        return count;
    }

    private void TraceProbes()
    {
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, probePipeline);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, layout, 0, 1, in set, 0, null);
        vk.CmdDispatch(cmd, (uint)(Math.Max(LastUpdatedProbes, LastFarUpdatedProbes) + 63) / 64, 2, 1);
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
