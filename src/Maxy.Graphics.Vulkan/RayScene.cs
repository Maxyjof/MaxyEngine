using System.Numerics;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    // The API receives a flat world-space triangle stream, without stable object IDs.
    // Limit the number of device allocations. All starts align to 256 triangles
    // so the shader can recover the global primitive ID from a 24-bit custom index.
    private const int RayBlockTriangles = 2048;
    private const int MaxRayBlocks = 512;

    private struct RayStructure
    {
        public AccelerationStructureKHR Handle;
        public HostBuffer Storage;
        public uint Count;
        public bool Pending, Update;
    }

    private sealed class RayBlock
    {
        public RayStructure Bottom;
        public Vector3[] Positions = [];
        public Vector3 Translation;
        public int First;

        public bool Prepare(ReadOnlySpan<Vertex> mesh, int first)
        {
            if (Positions.Length == mesh.Length && First == first)
            {
                // Compare with the actual BLAS input, never with accumulated frame deltas.
                if (Matches(mesh, Translation)) return false;
                var delta = mesh[0].Position - Positions[0];
                if (Matches(mesh, delta))
                {
                    Translation = delta;
                    return true;
                }
            }

            First = first;
            Translation = default;
            if (Positions.Length != mesh.Length) Positions = new Vector3[mesh.Length];
            for (int i = 0; i < mesh.Length; i++) Positions[i] = mesh[i].Position;
            Bottom.Pending = true;
            return true;
        }

        private bool Matches(ReadOnlySpan<Vertex> mesh, Vector3 delta)
        {
            for (int i = 0; i < mesh.Length; i++)
                if (mesh[i].Position != Positions[i] + delta) return false;
            return true;
        }
    }

    private readonly List<RayBlock> rayBlocks = [];
    private RayStructure rayTop;
    private HostBuffer rayInstance, rayScratch;
    private AccelerationStructureKHR RayTop => rayTop.Handle;

    /// <summary>Frames recording any acceleration structure work, including refits.</summary>
    public int RaySceneBuildCount { get; private set; }
    public int RayBlasCount => rayBlocks.Count;
    public int RayBlasBuildCount { get; private set; }
    public int RayBlasUpdateCount { get; private set; }
    public int RayTlasUpdateCount { get; private set; }

    /// <summary>Dedicated buffer capacities, excluding shared vertices and driver allocation padding.</summary>
    public ulong RaySceneBytes
    {
        get
        {
            ulong bytes = rayTop.Storage.Size + rayInstance.Size + rayScratch.Size;
            foreach (var block in rayBlocks) bytes += block.Bottom.Storage.Size;
            return bytes;
        }
    }

    private ulong DeviceAddress(HostBuffer buffer)
    {
        BufferDeviceAddressInfo info = new() { SType = StructureType.BufferDeviceAddressInfo, Buffer = buffer.Handle };
        return vk.GetBufferDeviceAddress(device, &info);
    }

    private AccelerationStructureGeometryKHR RayGeometry(RayBlock? block)
    {
        AccelerationStructureGeometryKHR geometry = new()
        {
            SType = StructureType.AccelerationStructureGeometryKhr,
            GeometryType = block == null ? GeometryTypeKHR.InstancesKhr : GeometryTypeKHR.TrianglesKhr,
            Flags = GeometryFlagsKHR.OpaqueBitKhr
        };
        if (block == null)
            geometry.Geometry.Instances = new()
            {
                SType = StructureType.AccelerationStructureGeometryInstancesDataKhr,
                Data = new() { DeviceAddress = DeviceAddress(rayInstance) }
            };
        else
            geometry.Geometry.Triangles = new()
            {
                SType = StructureType.AccelerationStructureGeometryTrianglesDataKhr,
                VertexFormat = Format.R32G32B32Sfloat,
                VertexData = new() { DeviceAddress = DeviceAddress(vertices) + (ulong)block.First * 3 * (ulong)sizeof(Vertex) },
                VertexStride = (ulong)sizeof(Vertex),
                MaxVertex = (uint)block.Positions.Length - 1,
                IndexType = IndexType.NoneKhr
            };
        return geometry;
    }

    private static AccelerationStructureBuildGeometryInfoKHR RayBuildInfo(AccelerationStructureGeometryKHR* geometry) => new()
    {
        SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
        Type = geometry->GeometryType == GeometryTypeKHR.InstancesKhr
            ? AccelerationStructureTypeKHR.TopLevelKhr : AccelerationStructureTypeKHR.BottomLevelKhr,
        Flags = BuildAccelerationStructureFlagsKHR.PreferFastBuildBitKhr | BuildAccelerationStructureFlagsKHR.AllowUpdateBitKhr,
        Mode = BuildAccelerationStructureModeKHR.BuildKhr,
        GeometryCount = 1,
        PGeometries = geometry
    };

    private ulong ReserveStructure(ref RayStructure target, RayBlock? block)
    {
        var geometry = RayGeometry(block);
        var info = RayBuildInfo(&geometry);
        uint count = block == null ? (uint)rayBlocks.Count : (uint)block.Positions.Length / 3;
        AccelerationStructureBuildSizesInfoKHR sizes = new() { SType = StructureType.AccelerationStructureBuildSizesInfoKhr };
        rayExtension!.GetAccelerationStructureBuildSizes(device, AccelerationStructureBuildTypeKHR.DeviceKhr, &info, &count, &sizes);
        if (target.Storage.Size < sizes.AccelerationStructureSize)
        {
            ReleaseStructure(ref target);
            target.Storage = NewBuffer(sizes.AccelerationStructureSize,
                BufferUsageFlags.AccelerationStructureStorageBitKhr | BufferUsageFlags.ShaderDeviceAddressBit, local: true);
            AccelerationStructureCreateInfoKHR create = new()
            {
                SType = StructureType.AccelerationStructureCreateInfoKhr, Type = info.Type,
                Size = target.Storage.Size, Buffer = target.Storage.Handle
            };
            Check(rayExtension.CreateAccelerationStructure(device, in create, null, out target.Handle));
        }
        target.Update = target.Count == count;
        target.Count = count;
        target.Pending = true;
        return target.Update ? sizes.UpdateScratchSize : sizes.BuildScratchSize;
    }

    private void PrepareRayScene(ReadOnlySpan<Vertex> mesh)
    {
        try
        {
            int triangles = mesh.Length / 3;
            int stride = RayBlockTriangles;
            while (triangles > stride * MaxRayBlocks) stride *= 2;
            int count = (triangles + stride - 1) / stride;
            bool changed = count != rayBlocks.Count;
            while (rayBlocks.Count > count)
            {
                ReleaseStructure(ref rayBlocks[^1].Bottom);
                rayBlocks.RemoveAt(rayBlocks.Count - 1);
            }
            ulong scratch = 0;
            for (int i = 0; i < count; i++)
            {
                if (i == rayBlocks.Count) rayBlocks.Add(new());
                var block = rayBlocks[i];
                int first = i * stride;
                changed |= block.Prepare(mesh.Slice(first * 3, Math.Min(stride, triangles - first) * 3), first);
                if (block.Bottom.Pending)
                    scratch = Math.Max(scratch, ReserveStructure(ref block.Bottom, block));
            }
            // Material-only edits are visible through the shared vertex buffer.
            if (!changed && !rayTop.Pending) return;

            ulong bytes = (ulong)sizeof(AccelerationStructureInstanceKHR) * (ulong)count;
            if (rayInstance.Size < bytes)
            {
                Release(ref rayInstance);
                rayInstance = NewBuffer(bytes, BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr |
                    BufferUsageFlags.ShaderDeviceAddressBit);
            }
            for (int i = 0; i < count; i++)
            {
                var block = rayBlocks[i];
                AccelerationStructureDeviceAddressInfoKHR address = new()
                {
                    SType = StructureType.AccelerationStructureDeviceAddressInfoKhr,
                    AccelerationStructure = block.Bottom.Handle
                };
                AccelerationStructureInstanceKHR item = new()
                {
                    Mask = 0xff,
                    InstanceCustomIndex = (uint)block.First / 256,
                    AccelerationStructureReference = rayExtension!.GetAccelerationStructureDeviceAddress(device, &address)
                };
                item.Transform.Matrix[0] = item.Transform.Matrix[5] = item.Transform.Matrix[10] = 1;
                item.Transform.Matrix[3] = block.Translation.X;
                item.Transform.Matrix[7] = block.Translation.Y;
                item.Transform.Matrix[11] = block.Translation.Z;
                ((AccelerationStructureInstanceKHR*)rayInstance.Address)[i] = item;
            }
            scratch = Math.Max(scratch, ReserveStructure(ref rayTop, null));
            ulong needed = Math.Max(1ul, scratch) + rayScratchAlignment - 1;
            if (rayScratch.Size < needed)
            {
                Release(ref rayScratch);
                rayScratch = NewBuffer(needed, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit, local: true);
            }
        }
        catch
        {
            DisposeRayScene();
            throw;
        }
    }

    private void RecordBuild(ref RayStructure target, RayBlock? block, ulong scratch)
    {
        var geometry = RayGeometry(block);
        var info = RayBuildInfo(&geometry);
        info.DstAccelerationStructure = target.Handle;
        if (target.Update)
        {
            info.Mode = BuildAccelerationStructureModeKHR.UpdateKhr;
            info.SrcAccelerationStructure = target.Handle;
        }
        info.ScratchData.DeviceAddress = scratch;
        AccelerationStructureBuildRangeInfoKHR range = new() { PrimitiveCount = target.Count };
        var ranges = &range;
        rayExtension!.CmdBuildAccelerationStructures(cmd, 1, &info, &ranges);
        target.Pending = false;
    }

    private void BuildRayScene()
    {
        if (!rayTop.Pending) return;
        const PipelineStageFlags build = PipelineStageFlags.AccelerationStructureBuildBitKhr;
        const AccessFlags read = AccessFlags.AccelerationStructureReadBitKhr;
        const AccessFlags write = AccessFlags.AccelerationStructureWriteBitKhr;
        ulong mask = rayScratchAlignment - 1ul;
        ulong scratch = (DeviceAddress(rayScratch) + mask) & ~mask;
        MemoryBarrier barrier = new() { SType = StructureType.MemoryBarrier, SrcAccessMask = write, DstAccessMask = read | write };
        foreach (var block in rayBlocks)
        {
            if (!block.Bottom.Pending) continue;
            RecordBuild(ref block.Bottom, block, scratch);
            if (block.Bottom.Update) RayBlasUpdateCount++;
            else RayBlasBuildCount++;
            // The next build reuses scratch and the TLAS reads the updated bounds.
            vk.CmdPipelineBarrier(cmd, build, build, 0, 1, &barrier, 0, null, 0, null);
        }
        RecordBuild(ref rayTop, null, scratch);
        if (rayTop.Update) RayTlasUpdateCount++;
        barrier.DstAccessMask = read;
        vk.CmdPipelineBarrier(cmd, build, PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit,
            0, 1, &barrier, 0, null, 0, null);
        RaySceneBuildCount++;
    }

    private void ReleaseStructure(ref RayStructure target)
    {
        if (target.Handle.Handle != 0)
            rayExtension!.DestroyAccelerationStructure(device, target.Handle, null);
        Release(ref target.Storage);
        target = default;
    }

    private void DisposeRayScene()
    {
        if (rayBlocks.Count == 0 && rayTop.Handle.Handle == 0) return;
        ReleaseStructure(ref rayTop);
        foreach (var block in rayBlocks) ReleaseStructure(ref block.Bottom);
        rayBlocks.Clear();
        Release(ref rayInstance);
        Release(ref rayScratch);
    }
}
