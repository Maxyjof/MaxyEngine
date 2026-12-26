using Silk.NET.Vulkan;
namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    private void SetupBindings()
    {
        SamplerCreateInfo sc = new()
        {
            SType = StructureType.SamplerCreateInfo,
            AddressModeU = SamplerAddressMode.ClampToEdge,
            AddressModeV = SamplerAddressMode.ClampToEdge,
            AddressModeW = SamplerAddressMode.ClampToEdge
        };
        Check(vk.CreateSampler(device, in sc, null, out sampler));
        var bindings = stackalloc DescriptorSetLayoutBinding[7];
        bindings[0] = new(0, DescriptorType.UniformBuffer, 1, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit);
        bindings[1] = new(1, DescriptorType.CombinedImageSampler, 1, ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit);
        bindings[2] = new(2, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit | ShaderStageFlags.FragmentBit);
        bindings[3] = new(3, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit | ShaderStageFlags.FragmentBit);
        bindings[4] = new(4, DescriptorType.StorageBuffer, 1, ShaderStageFlags.FragmentBit);
        bindings[5] = new(5, DescriptorType.StorageBuffer, 1, ShaderStageFlags.FragmentBit);
        if (SupportsRayQuery) bindings[6] = new(6, DescriptorType.AccelerationStructureKhr, 1, ShaderStageFlags.FragmentBit);
        DescriptorSetLayoutCreateInfo lc = new() { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = SupportsRayQuery ? 7u : 6u, PBindings = bindings };
        Check(vk.CreateDescriptorSetLayout(device, in lc, null, out setLayout));
        var sizes = stackalloc DescriptorPoolSize[4];
        sizes[0] = new(DescriptorType.UniformBuffer, 1);
        sizes[1] = new(DescriptorType.CombinedImageSampler, 1);
        sizes[2] = new(DescriptorType.StorageBuffer, 4);
        if (SupportsRayQuery) sizes[3] = new(DescriptorType.AccelerationStructureKhr, 1);
        DescriptorPoolCreateInfo pc = new() { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = SupportsRayQuery ? 4u : 3u, PPoolSizes = sizes };
        Check(vk.CreateDescriptorPool(device, in pc, null, out descriptors));
        var sl = setLayout;
        DescriptorSetAllocateInfo sa = new() { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = descriptors, DescriptorSetCount = 1, PSetLayouts = &sl };
        Check(vk.AllocateDescriptorSets(device, in sa, out set));
        var writes = stackalloc WriteDescriptorSet[2];
        DescriptorBufferInfo values = new(uniforms.Handle, 0, uniforms.Size);
        DescriptorImageInfo tex = new(sampler, lightMap.View, ImageLayout.DepthStencilReadOnlyOptimal);
        writes[0] = new()
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = set,
            DstBinding = 0,
            DescriptorCount = 1,
            DescriptorType = DescriptorType.UniformBuffer,
            PBufferInfo = &values
        };
        writes[1] = new()
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = set,
            DstBinding = 1,
            DescriptorCount = 1,
            DescriptorType = DescriptorType.CombinedImageSampler,
            PImageInfo = &tex
        };
        vk.UpdateDescriptorSets(device, 2, writes, 0, null);
        PipelineLayoutCreateInfo pl = new() { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &sl };
        Check(vk.CreatePipelineLayout(device, in pl, null, out layout));
    }
    private ShaderModule Shader(string name)
    {
        using var stream = ShaderPacks.Open(name);
        if (stream.Length is < 20 or > 16777216 || stream.Length % 4 != 0)
            throw new InvalidDataException($"SPIR-V 文件长度无效。{name}.spv");
        var code = new byte[stream.Length];
        stream.ReadExactly(code);
        if (BitConverter.ToUInt32(code) != 0x07230203)
            throw new InvalidDataException($"SPIR-V 文件头无效。{name}.spv");
        fixed (byte* bytes = code)
        {
            ShaderModuleCreateInfo ci = new() { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)code.Length, PCode = (uint*)bytes };
            Check(vk.CreateShaderModule(device, in ci, null, out var module));
            return module;
        }
    }
    private Pipeline NewPipeline(bool shadow, bool grid = false, bool sky = false, string world = "world.frag", bool inspect = false)
    {
        var vert = Shader(inspect ? "inspect.vert" : shadow ? "shadow.vert" : sky ? "sky.vert" : grid ? "grid.vert" : "world.vert");
        ShaderModule frag = default;
        try
        {
            if (!shadow) frag = Shader(sky ? "sky.frag" : grid ? "grid.frag" : world);
            fixed (byte* main = "main\0"u8)
            {
                var stages = stackalloc PipelineShaderStageCreateInfo[2];
                stages[0] = new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit, Module = vert, PName = main };
                stages[1] = new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit, Module = frag, PName = main };
                var bindings = stackalloc VertexInputBindingDescription[2];
                bindings[0] = new(0, (uint)sizeof(Vertex), VertexInputRate.Vertex);
                bindings[1] = new(1, sizeof(uint), VertexInputRate.Vertex);
                var attrs = stackalloc VertexInputAttributeDescription[4];
                attrs[0] = new(0, 0, Format.R32G32B32Sfloat, 0);
                attrs[1] = new(1, 0, Format.R32G32B32Sfloat, 12);
                attrs[2] = new(2, 0, Format.R32G32Sfloat, 24);
                attrs[3] = new(3, 0, Format.R32G32B32Sfloat, 32);
                if (inspect)
                {
                    attrs[1] = new(1, 0, Format.R32G32B32Sfloat, 32);
                    attrs[2] = new(2, 1, Format.R32Uint, 0);
                }
                PipelineVertexInputStateCreateInfo input = new()
                {
                    SType = StructureType.PipelineVertexInputStateCreateInfo,
                    VertexBindingDescriptionCount = grid || sky ? 0u : inspect ? 2u : 1u,
                    PVertexBindingDescriptions = bindings,
                    VertexAttributeDescriptionCount = grid || sky ? 0u : shadow ? 1u : inspect ? 3u : 4u,
                    PVertexAttributeDescriptions = attrs
                };
                PipelineInputAssemblyStateCreateInfo assembly = new() { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = PrimitiveTopology.TriangleList };
                PipelineViewportStateCreateInfo view = new() { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
                PipelineRasterizationStateCreateInfo raster = new() { SType = StructureType.PipelineRasterizationStateCreateInfo, LineWidth = 1 };
                PipelineMultisampleStateCreateInfo ms = new() { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = SampleCountFlags.Count1Bit };
                PipelineDepthStencilStateCreateInfo depthInfo = new()
                {
                    SType = StructureType.PipelineDepthStencilStateCreateInfo,
                    DepthTestEnable = true,
                    DepthWriteEnable = !grid && !sky,
                    DepthCompareOp = grid || sky ? CompareOp.LessOrEqual : CompareOp.Less
                };
                PipelineColorBlendAttachmentState outputInfo = new() { ColorWriteMask = (ColorComponentFlags)15 };
                if (grid)
                {
                    // Offset the overlay slightly to survive coplanar floors. Never write scene depth.
                    raster.DepthBiasEnable = true;
                    raster.DepthBiasConstantFactor = -8;
                    // Preserve the underlying motion slot in alpha when drawing the grid.
                    outputInfo.ColorWriteMask = (ColorComponentFlags)7;
                    outputInfo.BlendEnable = true;
                    outputInfo.SrcColorBlendFactor = BlendFactor.SrcAlpha;
                    outputInfo.SrcAlphaBlendFactor = BlendFactor.One;
                    outputInfo.DstColorBlendFactor = outputInfo.DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha;
                }
                PipelineColorBlendStateCreateInfo blend = new()
                {
                    SType = StructureType.PipelineColorBlendStateCreateInfo,
                    AttachmentCount = shadow ? 0u : 1u,
                    PAttachments = &outputInfo
                };
                var dynamicStates = stackalloc DynamicState[] { DynamicState.Viewport, DynamicState.Scissor };
                PipelineDynamicStateCreateInfo dyn = new() { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = 2, PDynamicStates = dynamicStates };
                Format format = Bgra;
                PipelineRenderingCreateInfo rendering = new()
                {
                    SType = StructureType.PipelineRenderingCreateInfo,
                    ColorAttachmentCount = shadow ? 0u : 1u,
                    PColorAttachmentFormats = &format,
                    DepthAttachmentFormat = Depth
                };
                GraphicsPipelineCreateInfo info = new()
                {
                    SType = StructureType.GraphicsPipelineCreateInfo,
                    PNext = &rendering,
                    StageCount = shadow ? 1u : 2u,
                    PStages = stages,
                    PVertexInputState = &input,
                    PInputAssemblyState = &assembly,
                    PViewportState = &view,
                    PRasterizationState = &raster,
                    PMultisampleState = &ms,
                    PDepthStencilState = &depthInfo,
                    PColorBlendState = &blend,
                    PDynamicState = &dyn,
                    Layout = layout
                };
                Check(vk.CreateGraphicsPipelines(device, default, 1, in info, null, out var created));
                return created;
            }
        }
        finally
        {
            vk.DestroyShaderModule(device, vert, null);
            vk.DestroyShaderModule(device, frag, null);
        }
    }
}
