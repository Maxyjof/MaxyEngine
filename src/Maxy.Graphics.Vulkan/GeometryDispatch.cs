using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    // Each record starts with VkDrawIndirectCommand, followed by the meshlet feedback.
    private const uint GeometryCommandStride = 32;
    private readonly record struct GeometryPush(uint Count, float Error, float Width, float Height);
    private DescriptorSetLayout geometrySetLayout;
    private DescriptorPool geometryPool;
    private DescriptorSet geometrySet;
    private PipelineLayout geometryLayout;
    private Pipeline geometryPipeline;

    private void CreateGeometryDispatch()
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[3];
        for (uint i = 0; i < 3; i++)
            bindings[i] = new(i, i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit);
        DescriptorSetLayoutCreateInfo setInfo = new()
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 3, PBindings = bindings
        };
        Check(vk.CreateDescriptorSetLayout(device, in setInfo, null, out geometrySetLayout));
        var sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new(DescriptorType.UniformBuffer, 1);
        sizes[1] = new(DescriptorType.StorageBuffer, 2);
        DescriptorPoolCreateInfo poolInfo = new()
        {
            SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 2, PPoolSizes = sizes
        };
        Check(vk.CreateDescriptorPool(device, in poolInfo, null, out geometryPool));
        var local = geometrySetLayout;
        DescriptorSetAllocateInfo allocation = new()
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = geometryPool,
            DescriptorSetCount = 1, PSetLayouts = &local
        };
        Check(vk.AllocateDescriptorSets(device, in allocation, out geometrySet));
        PushConstantRange range = new(ShaderStageFlags.ComputeBit, 0, (uint)sizeof(GeometryPush));
        PipelineLayoutCreateInfo layoutInfo = new()
        {
            SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &local,
            PushConstantRangeCount = 1, PPushConstantRanges = &range
        };
        Check(vk.CreatePipelineLayout(device, in layoutInfo, null, out geometryLayout));
        geometryPipeline = ComputePipeline("geometry.comp", geometryLayout);
    }

    private void RecordGeometry(int count)
    {
        if (count <= 0) return;
        if (geometryPipeline.Handle == 0)
        {
            try { CreateGeometryDispatch(); }
            catch { DisposeGeometryDispatch(); throw; }
        }

        // Draw waits on the last submission's fence before this set or its buffers are reused.
        var buffers = stackalloc DescriptorBufferInfo[3];
        buffers[0] = new(uniforms.Handle, 0, uniforms.Size);
        buffers[1] = new(geometryMetadata.Handle, 0, geometryMetadata.Size);
        buffers[2] = new(geometryCommands.Handle, 0, (ulong)count * GeometryCommandStride);
        var writes = stackalloc WriteDescriptorSet[3];
        for (uint i = 0; i < 3; i++)
            writes[i] = new()
            {
                SType = StructureType.WriteDescriptorSet, DstSet = geometrySet, DstBinding = i, DescriptorCount = 1,
                DescriptorType = i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer, PBufferInfo = buffers + i
            };
        vk.UpdateDescriptorSets(device, 3, writes, 0, null);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, geometryPipeline);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, geometryLayout, 0, 1, in geometrySet, 0, null);
        GeometryPush push = new((uint)count, Lighting.GeometryError, width, height);
        vk.CmdPushConstants(cmd, geometryLayout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(GeometryPush), &push);
        vk.CmdDispatch(cmd, ((uint)count + 63) / 64, 1, 1);

        MemoryBarrier ready = new()
        {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit,
            DstAccessMask = AccessFlags.IndirectCommandReadBit | AccessFlags.HostReadBit
        };
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit,
            PipelineStageFlags.DrawIndirectBit | PipelineStageFlags.HostBit, 0, 1, &ready, 0, null, 0, null);
    }

    private int DrawGeometry(int count)
    {
        if (count <= 0) return 0;
        ulong offset = 0;
        vk.CmdBindVertexBuffers(cmd, 0, 1, in geometryVertices.Handle, in offset);
        int batches = 0;
        for (uint first = 0; first < (uint)count;)
        {
            uint batch = Math.Min((uint)count - first, Math.Max(1u, geometryDrawLimit));
            vk.CmdDrawIndirect(cmd, geometryCommands.Handle, (ulong)first * GeometryCommandStride, batch, GeometryCommandStride);
            first += batch;
            batches++;
        }
        return batches;
    }

    private void DisposeGeometryDispatch()
    {
        vk.DestroyPipeline(device, geometryPipeline, null);
        vk.DestroyPipelineLayout(device, geometryLayout, null);
        vk.DestroyDescriptorPool(device, geometryPool, null);
        vk.DestroyDescriptorSetLayout(device, geometrySetLayout, null);
        geometryPipeline = default;
        geometryLayout = default;
        geometryPool = default;
        geometrySetLayout = default;
        geometrySet = default;
    }
}
