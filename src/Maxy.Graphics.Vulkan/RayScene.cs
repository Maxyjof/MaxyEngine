using System.Numerics;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    // Unannotated spans stay on the bounded-block path. A marked object is one TLAS instance.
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
        public Matrix4x4 World, Inverse;
        public bool IsObject;
        public int First, Users, NextUsers;

        public void Reset(ReadOnlySpan<Vertex> mesh, int first, Matrix4x4 world, bool annotated)
        {
            First = first;
            World = world;
            IsObject = annotated && world.M14 == 0 && world.M24 == 0 && world.M34 == 0 && world.M44 == 1 &&
                Matrix4x4.Invert(world, out Inverse);
            // Inverting an affine matrix can round its homogeneous component away from one.
            if (IsObject) Inverse.M44 = 1;
            if (Positions.Length != mesh.Length) Positions = new Vector3[mesh.Length];
            for (int i = 0; i < mesh.Length; i++) Positions[i] = mesh[i].Position;
            Bottom.Pending = true;
        }

        // The BLAS is anchored in the world coordinates at its most recent build.
        // Validate the proposed affine transform against actual vertices, never just the object ID.
        public bool Matches(ReadOnlySpan<Vertex> mesh, Matrix4x4 world, bool annotated, out Matrix4x4 transform)
        {
            transform = Matrix4x4.Identity;
            if (Positions.Length != mesh.Length) return false;
            if (annotated && IsObject && world != World)
            {
                transform = Inverse * world;
                float determinant = transform.GetDeterminant();
                if (!float.IsFinite(determinant) || MathF.Abs(determinant) < 1e-9f ||
                    transform.M14 != 0 || transform.M24 != 0 || transform.M34 != 0 || transform.M44 != 1)
                    return false;
                for (int i = 0; i < mesh.Length; i++)
                {
                    var error = Vector3.Transform(Positions[i], transform) - mesh[i].Position;
                    if (!(error.LengthSquared() <= 1e-10f)) return false;
                }
            }
            else
            {
                var delta = mesh[0].Position - Positions[0];
                for (int i = 0; i < mesh.Length; i++)
                    if (mesh[i].Position != Positions[i] + delta) return false;
                transform = Matrix4x4.CreateTranslation(delta);
            }
            return true;
        }
    }

    private readonly record struct RayKey(Guid Id, int AnonymousIndex);
    private readonly record struct RayPlacement(RayBlock Block, int First, Matrix4x4 Transform);
    private Dictionary<RayKey, RayPlacement> placements = [], nextPlacements = [];
    private readonly List<RayBlock> rayBlocks = [];
    public int RayInstanceCount => placements.Count;
    public int RaySharedInstances => RayInstanceCount - RayBlasCount;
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
        uint count = block == null ? (uint)placements.Count : (uint)block.Positions.Length / 3;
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

    private bool MatchInstances(ReadOnlySpan<Vertex> mesh, ReadOnlySpan<ObjectMotion> objects)
    {
        int triangles = mesh.Length / 3;
        int stride = RayBlockTriangles;
        while (triangles > stride * MaxRayBlocks) stride *= 2;
        nextPlacements.Clear();
        int anonymous = 0, obj = 0;
        bool changed = false;
        for (int first = 0; first < triangles;)
        {
            int length = triangles - first;
            Guid id = default;
            Matrix4x4 world = Matrix4x4.Identity;
            // The final slot consumes all remaining triangles, even with excessive annotations.
            if (nextPlacements.Count < MaxRayBlocks - 1)
            {
                if (obj < objects.Length)
                {
                    var item = objects[obj];
                    if (item.Id == Guid.Empty || item.First < first * 3 || item.First % 3 != 0 ||
                        item.Count <= 0 || item.Count % 3 != 0 || item.Count > mesh.Length - item.First)
                        throw new ArgumentException("Expected ordered, non-overlapping triangle spans.", nameof(objects));
                    if (item.First == first * 3)
                    {
                        id = item.Id;
                        length = item.Count / 3;
                        world = item.World;
                        obj++;
                    }
                    else length = item.First / 3 - first;
                }
                if (id == Guid.Empty) length = Math.Min(length, stride);
            }
            bool annotated = id != Guid.Empty;
            var key = new RayKey(id, annotated ? 0 : anonymous++);
            var span = mesh.Slice(first * 3, length * 3);
            placements.TryGetValue(key, out var previous);
            var block = previous.Block;
            Matrix4x4 transform = default;
            if (block == null || !block.Matches(span, world, annotated, out transform))
            {
                // Only share verified geometry. Never refit a shared block while peers still use it.
                block = null;
                if (annotated)
                {
                    foreach (var candidate in rayBlocks)
                    {
                        if (!candidate.IsObject || !candidate.Matches(span, world, true, out transform)) continue;
                        block = candidate;
                        break;
                    }
                }
                if (block == null)
                {
                    if (previous.Block is { Users: 1, NextUsers: 0 } unique) block = unique;
                    else rayBlocks.Add(block = new());
                    block.Reset(span, first, world, annotated);
                    transform = Matrix4x4.Identity;
                    changed = true;
                }
            }
            var placement = new RayPlacement(block, first, transform);
            if (!nextPlacements.TryAdd(key, placement))
                throw new ArgumentException("Duplicate object ID.", nameof(objects));
            changed |= previous != placement;
            block.NextUsers++;
            first += length;
        }
        changed |= nextPlacements.Count != placements.Count;
        (placements, nextPlacements) = (nextPlacements, placements);
        nextPlacements.Clear();
        for (int i = rayBlocks.Count - 1; i >= 0; i--)
        {
            var block = rayBlocks[i];
            block.Users = block.NextUsers;
            block.NextUsers = 0;
            if (block.Users != 0) continue;
            ReleaseStructure(ref block.Bottom);
            rayBlocks.RemoveAt(i);
        }
        return changed;
    }

    private void PrepareRayScene(ReadOnlySpan<Vertex> mesh, ReadOnlySpan<ObjectMotion> objects)
    {
        try
        {
            bool changed = MatchInstances(mesh, objects);
            int count = placements.Count;
            ulong scratch = 0;
            foreach (var block in rayBlocks)
            {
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
            int slot = 0;
            foreach (var placement in placements.Values)
            {
                var block = placement.Block;
                AccelerationStructureDeviceAddressInfoKHR address = new()
                {
                    SType = StructureType.AccelerationStructureDeviceAddressInfoKhr,
                    AccelerationStructure = block.Bottom.Handle
                };
                AccelerationStructureInstanceKHR item = new()
                {
                    Mask = 0xff,
                    InstanceCustomIndex = (uint)placement.First,
                    AccelerationStructureReference = rayExtension!.GetAccelerationStructureDeviceAddress(device, &address)
                };
                // Numerics row-vector matrices become Vulkan 3 x 4 row-major transforms.
                var m = placement.Transform;
                var t = item.Transform.Matrix;
                t[0] = m.M11; t[1] = m.M21; t[2] = m.M31; t[3] = m.M41;
                t[4] = m.M12; t[5] = m.M22; t[6] = m.M32; t[7] = m.M42;
                t[8] = m.M13; t[9] = m.M23; t[10] = m.M33; t[11] = m.M43;
                ((AccelerationStructureInstanceKHR*)rayInstance.Address)[slot++] = item;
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
        placements.Clear();
        nextPlacements.Clear();
        Release(ref rayInstance);
        Release(ref rayScratch);
    }
}
