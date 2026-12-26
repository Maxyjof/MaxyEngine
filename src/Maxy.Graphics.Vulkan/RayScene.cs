using System.Numerics;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    // The renderer uploads a single world-space triangle list. Its primitive IDs
    // index the same vertices used for rasterization and hit material lookup.
    private struct RayStructure
    {
        public AccelerationStructureKHR Handle;
        public HostBuffer Storage;
    }

    private RayStructure rayBottom, rayTop;
    private HostBuffer rayInstance, rayScratch;
    private Vector3[] rayPositions = [];
    private int rayVertexCount;
    private bool rayBuildPending;
    private AccelerationStructureKHR RayTop => rayTop.Handle;

    /// <summary>Recorded BLAS/TLAS build pairs over the renderer's lifetime.</summary>
    public int RaySceneBuildCount { get; private set; }

    /// <summary>Dedicated buffer capacities, excluding shared vertices and driver allocation padding.</summary>
    public ulong RaySceneBytes => rayBottom.Storage.Size + rayTop.Storage.Size + rayInstance.Size + rayScratch.Size;

    private ulong DeviceAddress(HostBuffer buffer)
    {
        BufferDeviceAddressInfo info = new() { SType = StructureType.BufferDeviceAddressInfo, Buffer = buffer.Handle };
        return vk.GetBufferDeviceAddress(device, &info);
    }

    private AccelerationStructureGeometryKHR RayGeometry(bool top)
    {
        AccelerationStructureGeometryKHR geometry = new()
        {
            SType = StructureType.AccelerationStructureGeometryKhr,
            GeometryType = top ? GeometryTypeKHR.InstancesKhr : GeometryTypeKHR.TrianglesKhr,
            Flags = GeometryFlagsKHR.OpaqueBitKhr
        };
        if (top)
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
                VertexData = new() { DeviceAddress = DeviceAddress(vertices) },
                VertexStride = (ulong)sizeof(Vertex),
                MaxVertex = (uint)rayVertexCount - 1,
                IndexType = IndexType.NoneKhr
            };
        return geometry;
    }

    private static AccelerationStructureBuildGeometryInfoKHR RayBuildInfo(AccelerationStructureGeometryKHR* geometry) => new()
    {
        SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
        Type = geometry->GeometryType == GeometryTypeKHR.InstancesKhr
            ? AccelerationStructureTypeKHR.TopLevelKhr : AccelerationStructureTypeKHR.BottomLevelKhr,
        Flags = BuildAccelerationStructureFlagsKHR.PreferFastBuildBitKhr,
        Mode = BuildAccelerationStructureModeKHR.BuildKhr,
        GeometryCount = 1,
        PGeometries = geometry
    };

    private ulong ReserveStructure(ref RayStructure target, bool top)
    {
        var geometry = RayGeometry(top);
        var info = RayBuildInfo(&geometry);
        uint count = top ? 1u : (uint)rayVertexCount / 3;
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
        return sizes.BuildScratchSize;
    }

    private bool SamePositions(ReadOnlySpan<Vertex> mesh)
    {
        if (mesh.Length != rayVertexCount) return false;
        for (int i = 0; i < mesh.Length; i++)
            if (mesh[i].Position != rayPositions[i]) return false;
        return true;
    }

    private void PrepareRayScene(ReadOnlySpan<Vertex> mesh)
    {
        if (rayExtension == null || mesh.Length < 3)
        {
            DisposeRayScene();
            return;
        }
        // Material-only edits are visible through the shared vertex buffer.
        if (SamePositions(mesh)) return;

        try
        {
            if (rayPositions.Length < mesh.Length) rayPositions = new Vector3[mesh.Length];
            rayVertexCount = mesh.Length;
            for (int i = 0; i < mesh.Length; i++) rayPositions[i] = mesh[i].Position;

            var bottomScratch = ReserveStructure(ref rayBottom, false);
            if (rayInstance.Size == 0)
                rayInstance = NewBuffer((ulong)sizeof(AccelerationStructureInstanceKHR),
                    BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr | BufferUsageFlags.ShaderDeviceAddressBit);
            AccelerationStructureDeviceAddressInfoKHR address = new()
            {
                SType = StructureType.AccelerationStructureDeviceAddressInfoKhr,
                AccelerationStructure = rayBottom.Handle
            };
            AccelerationStructureInstanceKHR item = new()
            {
                Mask = 0xff,
                AccelerationStructureReference = rayExtension.GetAccelerationStructureDeviceAddress(device, &address)
            };
            item.Transform.Matrix[0] = item.Transform.Matrix[5] = item.Transform.Matrix[10] = 1;
            *(AccelerationStructureInstanceKHR*)rayInstance.Address = item;
            var topScratch = ReserveStructure(ref rayTop, true);
            var needed = Math.Max(bottomScratch, topScratch) + rayScratchAlignment - 1;
            if (rayScratch.Size < needed)
            {
                Release(ref rayScratch);
                rayScratch = NewBuffer(needed, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit, local: true);
            }
            rayBuildPending = true;
        }
        catch
        {
            DisposeRayScene();
            throw;
        }
    }

    private void RecordBuild(bool top, ulong scratch)
    {
        var geometry = RayGeometry(top);
        var info = RayBuildInfo(&geometry);
        info.DstAccelerationStructure = top ? rayTop.Handle : rayBottom.Handle;
        info.ScratchData.DeviceAddress = scratch;
        AccelerationStructureBuildRangeInfoKHR range = new() { PrimitiveCount = top ? 1u : (uint)rayVertexCount / 3 };
        var ranges = &range;
        rayExtension!.CmdBuildAccelerationStructures(cmd, 1, &info, &ranges);
    }

    private void BuildRayScene()
    {
        if (!rayBuildPending) return;
        const PipelineStageFlags build = PipelineStageFlags.AccelerationStructureBuildBitKhr;
        const AccessFlags read = AccessFlags.AccelerationStructureReadBitKhr;
        const AccessFlags write = AccessFlags.AccelerationStructureWriteBitKhr;
        ulong mask = rayScratchAlignment - 1ul;
        ulong scratch = (DeviceAddress(rayScratch) + mask) & ~mask;
        RecordBuild(false, scratch);
        // The second build reads the BLAS and reuses the same scratch range.
        MemoryBarrier barrier = new() { SType = StructureType.MemoryBarrier, SrcAccessMask = write, DstAccessMask = read | write };
        vk.CmdPipelineBarrier(cmd, build, build, 0, 1, &barrier, 0, null, 0, null);
        RecordBuild(true, scratch);
        barrier.DstAccessMask = read;
        vk.CmdPipelineBarrier(cmd, build, PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit,
            0, 1, &barrier, 0, null, 0, null);
        rayBuildPending = false;
        RaySceneBuildCount++;
    }

    private void ReleaseStructure(ref RayStructure target)
    {
        if (target.Handle.Handle != 0)
            rayExtension!.DestroyAccelerationStructure(device, target.Handle, null);
        target.Handle = default;
        Release(ref target.Storage);
    }

    private void DisposeRayScene()
    {
        if (rayVertexCount == 0) return;
        ReleaseStructure(ref rayTop);
        ReleaseStructure(ref rayBottom);
        Release(ref rayInstance);
        Release(ref rayScratch);
        rayBuildPending = false;
        rayVertexCount = 0;
        rayPositions = [];
    }
}
