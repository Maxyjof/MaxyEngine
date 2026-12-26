using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    private Pipeline activeWorldPipeline, softwarePipeline, hardwarePipeline;
    public bool ReflectionsActive { get; private set; }
    public bool UsingHardwareRayTracing { get; private set; }

    private void PrepareReflections(ReadOnlySpan<Vertex> mesh, ReadOnlySpan<ObjectMotion> objects, bool preview)
    {
        ReflectionsActive = Lighting.Reflections && !preview && mesh.Length >= 3 &&
            (ulong)mesh.Length * (ulong)sizeof(Vertex) <= storageLimit;
        UsingHardwareRayTracing = ReflectionsActive && Lighting.HardwareRayTracing && SupportsRayQuery &&
            mesh.Length / 3 <= (1 << 24); // Exact base triangle in the instance's 24-bit custom index.
        ReflectionsActive &= UsingHardwareRayTracing || hasSoftwareShader;
        activeWorldPipeline = worldPipeline;
        if (!UsingHardwareRayTracing && RayTop.Handle != 0) DisposeRayScene();
        if ((!ReflectionsActive || UsingHardwareRayTracing) && reflectionBvh.Size != 0) DisposeBvh();
        if (!ReflectionsActive) return;

        var writes = stackalloc WriteDescriptorSet[2];
        DescriptorBufferInfo geometry = new(vertices.Handle, 0, (ulong)mesh.Length * (ulong)sizeof(Vertex));
        writes[0] = Storage(4, &geometry);
        if (UsingHardwareRayTracing)
        {
            if (hardwarePipeline.Handle == 0) hardwarePipeline = NewPipeline(false, world: "hardware.frag");
            PrepareRayScene(mesh, objects);
            var top = RayTop;
            WriteDescriptorSetAccelerationStructureKHR scene = new()
            {
                SType = StructureType.WriteDescriptorSetAccelerationStructureKhr,
                AccelerationStructureCount = 1, PAccelerationStructures = &top
            };
            writes[1] = new()
            {
                SType = StructureType.WriteDescriptorSet, PNext = &scene, DstSet = set, DstBinding = 6,
                DescriptorCount = 1, DescriptorType = DescriptorType.AccelerationStructureKhr
            };
            vk.UpdateDescriptorSets(device, 2, writes, 0, null);
            activeWorldPipeline = hardwarePipeline;
        }
        else
        {
            if (softwarePipeline.Handle == 0) softwarePipeline = NewPipeline(false, world: "software.frag");
            PrepareBvh(mesh);
            DescriptorBufferInfo nodes = new(reflectionBvh.Handle, 0, reflectionBvh.Size);
            writes[1] = Storage(5, &nodes);
            vk.UpdateDescriptorSets(device, 2, writes, 0, null);
            activeWorldPipeline = softwarePipeline;
        }

        WriteDescriptorSet Storage(uint binding, DescriptorBufferInfo* buffer) => new()
        {
            SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = binding,
            DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, PBufferInfo = buffer
        };
    }

    private void DisposeReflections()
    {
        DisposeRayScene();
        rayExtension?.Dispose();
        rayExtension = null;
        DisposeBvh();
        vk.DestroyPipeline(device, hardwarePipeline, null);
        vk.DestroyPipeline(device, softwarePipeline, null);
    }
}
