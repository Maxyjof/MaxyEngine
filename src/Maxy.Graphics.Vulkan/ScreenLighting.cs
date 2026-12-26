using System.Numerics;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    private DescriptorSetLayout screenSetLayout;
    private PipelineLayout screenLayout;
    private DescriptorPool screenPool;
    private DescriptorSet screenSet;
    private Pipeline traceScreen, filterScreen, composeScreen;
    private HostBuffer rawScreen, previousScreen, currentScreen;
    private Matrix4x4 previousCamera;
    private LightingSettings? previousLighting;
    private uint storageLimit;
    private bool screenActive;
    public int ScreenHistoryLength { get; private set; }

    private Pipeline ComputePipeline(string name, PipelineLayout target)
    {
        var module = Shader(name);
        try
        {
            fixed (byte* main = "main\0"u8)
            {
                ComputePipelineCreateInfo ci = new()
                {
                    SType = StructureType.ComputePipelineCreateInfo, Layout = target,
                    Stage = new() { SType = StructureType.PipelineShaderStageCreateInfo,
                        Stage = ShaderStageFlags.ComputeBit, Module = module, PName = main }
                };
                Check(vk.CreateComputePipelines(device, default, 1, in ci, null, out var pipeline));
                return pipeline;
            }
        }
        finally { vk.DestroyShaderModule(device, module, null); }
    }

    private void CreateScreenPipelines()
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[7];
        for (uint i = 0; i < 7; i++)
            bindings[i] = new(i, i == 0 ? DescriptorType.UniformBuffer :
                i <= 2 ? DescriptorType.CombinedImageSampler : DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit);
        DescriptorSetLayoutCreateInfo lc = new() { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 7, PBindings = bindings };
        Check(vk.CreateDescriptorSetLayout(device, in lc, null, out screenSetLayout));
        var sizes = stackalloc DescriptorPoolSize[3];
        sizes[0] = new(DescriptorType.UniformBuffer, 1);
        sizes[1] = new(DescriptorType.CombinedImageSampler, 2);
        sizes[2] = new(DescriptorType.StorageBuffer, 4);
        DescriptorPoolCreateInfo pc = new() { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 3, PPoolSizes = sizes };
        Check(vk.CreateDescriptorPool(device, in pc, null, out screenPool));
        var sl = screenSetLayout;
        DescriptorSetAllocateInfo sa = new() { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = screenPool, DescriptorSetCount = 1, PSetLayouts = &sl };
        Check(vk.AllocateDescriptorSets(device, in sa, out screenSet));
        PipelineLayoutCreateInfo pl = new() { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &sl };
        Check(vk.CreatePipelineLayout(device, in pl, null, out screenLayout));
        traceScreen = ComputePipeline("screen.comp", screenLayout);
        filterScreen = ComputePipeline("denoise.comp", screenLayout);
        composeScreen = ComputePipeline("compose.comp", screenLayout);
    }

    private void ReleaseScreenBuffers()
    {
        Release(ref previousScreen);
        Release(ref currentScreen);
        Release(ref rawScreen);
        ScreenHistoryLength = 0;
    }

    private void DisposeScreen()
    {
        ReleaseScreenBuffers();
        vk.DestroyPipeline(device, traceScreen, null);
        vk.DestroyPipeline(device, filterScreen, null);
        vk.DestroyPipeline(device, composeScreen, null);
        vk.DestroyPipelineLayout(device, screenLayout, null);
        vk.DestroyDescriptorPool(device, screenPool, null);
        vk.DestroyDescriptorSetLayout(device, screenSetLayout, null);
    }

    // Each Draw waits for its fence. Updating this set and swapping history is safe here.
    private void BindScreen()
    {
        var images = stackalloc DescriptorImageInfo[2];
        images[0] = new(sampler, color.View, ImageLayout.ShaderReadOnlyOptimal);
        images[1] = new(sampler, depth.View, ImageLayout.DepthStencilReadOnlyOptimal);
        var buffers = stackalloc DescriptorBufferInfo[7];
        buffers[0] = new(uniforms.Handle, 0, uniforms.Size);
        buffers[3] = new(rawScreen.Handle, 0, rawScreen.Size);
        buffers[4] = new(previousScreen.Handle, 0, previousScreen.Size);
        buffers[5] = new(currentScreen.Handle, 0, currentScreen.Size);
        buffers[6] = new(output.Handle, 0, output.Size);
        var writes = stackalloc WriteDescriptorSet[7];
        for (uint i = 0; i < 7; i++)
        {
            bool image = i is 1 or 2;
            writes[i] = new()
            {
                SType = StructureType.WriteDescriptorSet, DstSet = screenSet, DstBinding = i, DescriptorCount = 1,
                DescriptorType = image ? DescriptorType.CombinedImageSampler : i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer,
                PBufferInfo = image ? null : buffers + i, PImageInfo = image ? images + i - 1 : null
            };
        }
        vk.UpdateDescriptorSets(device, 7, writes, 0, null);
    }

    private bool CameraCut(Matrix4x4 camera, Matrix4x4 inverse)
    {
        if (camera == previousCamera) return false;
        // A large jump can leave the old and new depth ranges overlapping even with no shared surfaces.
        var transform = inverse * previousCamera;
        var center = Vector4.Transform(new Vector4(0, 0, .97f, 1), transform);
        return center.W is < .4f or > 2.5f || center.Z < 0 || center.Z > center.W ||
            MathF.Max(MathF.Abs(center.X), MathF.Abs(center.Y)) > center.W * .65f ||
            transform.M11 < .2f || transform.M22 < .2f;
    }

    private void PrepareScreen(Matrix4x4 camera, bool preview)
    {
        ulong bytes = (ulong)((width + 1) / 2) * (ulong)((height + 1) / 2) * 16;
        screenActive = !preview && SupportsRealtimeGI && hasScreenShaders && Lighting.RealtimeGI && Lighting.ScreenGI &&
            Lighting.ScreenStrength > 0 && bytes <= storageLimit && output.Size <= storageLimit;
        if (!screenActive)
        {
            if (rawScreen.Size != 0) ReleaseScreenBuffers();
            return;
        }

        if (screenLayout.Handle == 0) CreateScreenPipelines();
        if (rawScreen.Size == 0)
        {
            rawScreen = NewBuffer(bytes, BufferUsageFlags.StorageBufferBit, true);
            currentScreen = NewBuffer(bytes, BufferUsageFlags.StorageBufferBit, true);
            previousScreen = NewBuffer(bytes, BufferUsageFlags.StorageBufferBit, true);
        }
        var u = (Vector4*)uniforms.Address;
        if (previousLighting != Lighting || CameraCut(camera, *(Matrix4x4*)(u + 9))) ScreenHistoryLength = 0;
        *(Matrix4x4*)(u + 19) = previousCamera;
        u[23] = new(ScreenHistoryLength % 64, ScreenHistoryLength > 0 ? 1 : 0,
            Lighting.Denoise ? 1 : 0, Lighting.ScreenStrength);
        previousLighting = Lighting;
        previousCamera = camera;
        BindScreen();
    }

    private void RunScreen()
    {
        const PipelineStageFlags compute = PipelineStageFlags.ComputeShaderBit;
        Barrier(color, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.ColorAttachmentOutputBit, compute, AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);
        Barrier(depth, ImageLayout.DepthStencilAttachmentOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
            PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit, compute,
            AccessFlags.DepthStencilAttachmentWriteBit, AccessFlags.ShaderReadBit);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, screenLayout, 0, 1, in screenSet, 0, null);
        void Dispatch(Pipeline pass, int tile)
        {
            vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, pass);
            vk.CmdDispatch(cmd, (uint)((width + tile - 1) / tile), (uint)((height + tile - 1) / tile), 1);
        }
        MemoryBarrier ready = new()
        {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.ShaderReadBit
        };
        Dispatch(traceScreen, 16);
        vk.CmdPipelineBarrier(cmd, compute, compute, 0, 1, &ready, 0, null, 0, null);
        Dispatch(filterScreen, 16);
        vk.CmdPipelineBarrier(cmd, compute, compute, 0, 1, &ready, 0, null, 0, null);
        Dispatch(composeScreen, 8);
        (previousScreen, currentScreen) = (currentScreen, previousScreen);
        ScreenHistoryLength = ScreenHistoryLength == int.MaxValue ? 1 : ScreenHistoryLength + 1;
    }
}
