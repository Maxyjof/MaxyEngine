using System.Numerics;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    private DescriptorSetLayout uiSetLayout;
    private PipelineLayout uiLayout;
    private DescriptorPool uiPool;
    private DescriptorSet uiSet;
    private Pipeline uiPipeline;
    private HostBuffer uiUniforms, uiPixels, uiMask;
    private Matrix4x4 uiWorld;
    private Vector2 uiSize, uiTextureSize;
    private int uiLeft, uiTop, uiWidth, uiHeight;
    private bool uiActive, uiDoubleSided;

    /// <summary>Bind a centered, front-facing (+Z) panel with tightly packed premultiplied BGRA pixels.</summary>
    public void SetUiSurface(Matrix4x4 world, Vector2 size, ReadOnlySpan<byte> bgra, int width, int height, bool doubleSided = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!supportsCompute) throw new NotSupportedException("World UI requires a compute queue.");
        if (width <= 0 || height <= 0 || bgra.Length != (long)width * height * 4 || bgra.Length > storageLimit)
            throw new ArgumentException("Invalid UI texture dimensions or buffer size.", nameof(bgra));
        SetUiSurfacePose(world, size, doubleSided);
        if (uiPixels.Size != (ulong)bgra.Length)
        {
            Release(ref uiPixels);
            uiPixels = NewBuffer((ulong)bgra.Length, BufferUsageFlags.StorageBufferBit);
        }
        bgra.CopyTo(new Span<byte>(uiPixels.Address, bgra.Length));
        uiTextureSize = new(width, height);
    }

    public void SetUiSurfacePose(Matrix4x4 world, Vector2 size, bool doubleSided = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!(size.X > 0 && size.Y > 0 && float.IsFinite(size.X) && float.IsFinite(size.Y)))
            throw new ArgumentOutOfRangeException(nameof(size));
        if (world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1 ||
            !float.IsFinite(world.GetDeterminant()) || !Matrix4x4.Invert(world, out _))
            throw new ArgumentException("Expected an invertible affine transform.", nameof(world));
        uiActive = false;
        uiWorld = world;
        uiDoubleSided = doubleSided;
        uiSize = size;
    }

    public void ClearUiSurface()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        uiActive = false;
        if (uiPixels.Size != 0) Release(ref uiPixels);
        if (uiMask.Size != 0) Release(ref uiMask);
    }

    /// <summary>Coverage after clipping, texture alpha and opaque scene depth in the latest Draw.</summary>
    public bool UiVisibleAt(Vector2 viewportUv)
    {
        if (!uiActive || disposed || !(viewportUv.X is >= 0 and < 1 && viewportUv.Y is >= 0 and < 1)) return false;
        int x = (int)(viewportUv.X * width) - uiLeft, y = (int)(viewportUv.Y * height) - uiTop;
        return (uint)x < uiWidth && (uint)y < uiHeight && ((uint*)uiMask.Address)[y * uiWidth + x] != 0;
    }

    private bool UiBounds(Matrix4x4 transform)
    {
        Vector2 min = Vector2.One, max = Vector2.Zero;
        for (int i = 0; i < 4; i++)
        {
            var corner = new Vector4(((i & 1) - .5f) * uiSize.X, ((i >> 1) - .5f) * uiSize.Y, 0, 1);
            var clip = Vector4.Transform(corner, transform);
            // Crossing the eye plane makes a projected corner box unreliable.
            if (clip.W <= 0) { min = Vector2.Zero; max = Vector2.One; break; }
            var uv = new Vector2(.5f + .5f * clip.X / clip.W, .5f - .5f * clip.Y / clip.W);
            min = Vector2.Min(min, uv);
            max = Vector2.Max(max, uv);
        }
        uiLeft = (int)(Math.Max(0, min.X) * width);
        uiTop = (int)(Math.Max(0, min.Y) * height);
        uiWidth = (int)MathF.Ceiling(Math.Min(1, max.X) * width) - uiLeft;
        uiHeight = (int)MathF.Ceiling(Math.Min(1, max.Y) * height) - uiTop;
        return uiWidth > 0 && uiHeight > 0;
    }

    private void PrepareUi(Matrix4x4 camera, bool preview)
    {
        uiActive = false;
        if (preview || uiPixels.Size == 0 || output.Size > storageLimit) return;
        var transform = uiWorld * camera;
        if (!Matrix4x4.Invert(transform, out var inverse) || !UiBounds(transform)) return;
        if (uiLayout.Handle == 0) CreateUiPipeline();
        ulong bytes = (ulong)uiWidth * (ulong)uiHeight * 4;
        if (uiMask.Size < bytes)
        {
            Release(ref uiMask);
            uiMask = NewBuffer(Math.Min(storageLimit, BitOperations.RoundUpToPowerOf2(bytes)), BufferUsageFlags.StorageBufferBit);
        }
        var data = (Vector4*)uiUniforms.Address;
        // Reflect only the local depth axis for a back view. UVs stay in the authored frame.
        if (uiDoubleSided && inverse.M33 * inverse.M44 > inverse.M43 * inverse.M34)
            inverse *= Matrix4x4.CreateScale(1, 1, -1);
        *(Matrix4x4*)data = inverse;
        data[4] = new(uiSize, uiTextureSize.X, uiTextureSize.Y);
        data[5] = new(uiLeft, uiTop, uiWidth, uiHeight);
        BindUi();
        uiActive = true;
    }

    private void RunUi()
    {
        const PipelineStageFlags compute = PipelineStageFlags.ComputeShaderBit;
        if (!screenActive)
            Barrier(depth, ImageLayout.DepthStencilAttachmentOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
                PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit, compute,
                AccessFlags.DepthStencilAttachmentWriteBit, AccessFlags.ShaderReadBit);
        MemoryBarrier ready = new()
        {
            SType = StructureType.MemoryBarrier,
            SrcAccessMask = screenActive ? AccessFlags.ShaderWriteBit : AccessFlags.TransferWriteBit,
            DstAccessMask = AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit
        };
        vk.CmdPipelineBarrier(cmd, screenActive ? compute : PipelineStageFlags.TransferBit, compute, 0, 1, &ready, 0, null, 0, null);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, uiLayout, 0, 1, in uiSet, 0, null);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, uiPipeline);
        vk.CmdDispatch(cmd, (uint)((uiWidth + 7) / 8), (uint)((uiHeight + 7) / 8), 1);
    }

    private void DisposeUi()
    {
        Release(ref uiPixels);
        Release(ref uiMask);
        Release(ref uiUniforms);
        vk.DestroyPipeline(device, uiPipeline, null);
        vk.DestroyPipelineLayout(device, uiLayout, null);
        vk.DestroyDescriptorPool(device, uiPool, null);
        vk.DestroyDescriptorSetLayout(device, uiSetLayout, null);
    }

    private void CreateUiPipeline()
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[5];
        for (uint i = 0; i < 5; i++)
            bindings[i] = new(i, i == 0 ? DescriptorType.UniformBuffer :
                i == 1 ? DescriptorType.CombinedImageSampler : DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit);
        DescriptorSetLayoutCreateInfo lc = new() { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 5, PBindings = bindings };
        Check(vk.CreateDescriptorSetLayout(device, in lc, null, out uiSetLayout));
        var sizes = stackalloc DescriptorPoolSize[3];
        sizes[0] = new(DescriptorType.UniformBuffer, 1);
        sizes[1] = new(DescriptorType.CombinedImageSampler, 1);
        sizes[2] = new(DescriptorType.StorageBuffer, 3);
        DescriptorPoolCreateInfo pc = new() { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 3, PPoolSizes = sizes };
        Check(vk.CreateDescriptorPool(device, in pc, null, out uiPool));
        var sl = uiSetLayout;
        DescriptorSetAllocateInfo sa = new() { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = uiPool, DescriptorSetCount = 1, PSetLayouts = &sl };
        Check(vk.AllocateDescriptorSets(device, in sa, out uiSet));
        PipelineLayoutCreateInfo pl = new() { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &sl };
        Check(vk.CreatePipelineLayout(device, in pl, null, out uiLayout));
        uiPipeline = ComputePipeline("ui.comp", uiLayout);
        uiUniforms = NewBuffer(96, BufferUsageFlags.UniformBufferBit);
    }

    private void BindUi()
    {
        DescriptorImageInfo image = new(sampler, depth.View, ImageLayout.DepthStencilReadOnlyOptimal);
        var buffers = stackalloc DescriptorBufferInfo[5];
        buffers[0] = new(uiUniforms.Handle, 0, uiUniforms.Size);
        buffers[2] = new(uiPixels.Handle, 0, uiPixels.Size);
        buffers[3] = new(output.Handle, 0, output.Size);
        buffers[4] = new(uiMask.Handle, 0, uiMask.Size);
        var writes = stackalloc WriteDescriptorSet[5];
        for (uint i = 0; i < 5; i++)
        {
            writes[i] = new()
            {
                SType = StructureType.WriteDescriptorSet, DstSet = uiSet, DstBinding = i, DescriptorCount = 1,
                DescriptorType = i == 1 ? DescriptorType.CombinedImageSampler : i == 0 ? DescriptorType.UniformBuffer : DescriptorType.StorageBuffer,
                PBufferInfo = i == 1 ? null : buffers + i, PImageInfo = i == 1 ? &image : null
            };
        }
        vk.UpdateDescriptorSets(device, 5, writes, 0, null);
    }
}
