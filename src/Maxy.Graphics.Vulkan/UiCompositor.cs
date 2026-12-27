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
    public const int MaxUiSurfaces = 8;
    public readonly record struct UiLayer(Matrix4x4 World, Vector2 Size, int Width, int Height,
        bool DoubleSided, ReadOnlyMemory<byte> Pixels, int Revision = 0);

    private readonly UiLayer[] uiLayers = new UiLayer[MaxUiSurfaces];
    private int uiCount, uiLeft, uiTop, uiWidth, uiHeight;
    private bool uiActive;

    public void SetUiSurface(Matrix4x4 world, Vector2 size, ReadOnlySpan<byte> bgra, int width, int height, bool doubleSided = false)
        => SetUiSurfaces([new(world, size, width, height, doubleSided, bgra.ToArray())]);

    private static void ValidatePose(Matrix4x4 world, Vector2 size)
    {
        if (!(size.X > 0 && size.Y > 0 && float.IsFinite(size.X) && float.IsFinite(size.Y)))
            throw new ArgumentOutOfRangeException(nameof(size));
        if (world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1 ||
            !float.IsFinite(world.GetDeterminant()) || !Matrix4x4.Invert(world, out _))
            throw new ArgumentException("Expected an invertible affine transform.", nameof(world));
    }

    /// <summary>Premultiplied BGRA. Increment Revision when editing an existing pixel buffer in place.</summary>
    public void SetUiSurfaces(ReadOnlySpan<UiLayer> layers)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (layers.Length == 0) { ClearUiSurface(); return; }
        if (layers.Length > MaxUiSurfaces) throw new ArgumentOutOfRangeException(nameof(layers));
        if (!supportsCompute) throw new NotSupportedException("World UI requires a compute queue.");
        long total = 0;
        foreach (var layer in layers)
        {
            ValidatePose(layer.World, layer.Size);
            if (layer.Width <= 0 || layer.Height <= 0 || (long)layer.Width * layer.Height * 4 != layer.Pixels.Length)
                throw new ArgumentException("Invalid UI texture dimensions or buffer size.", nameof(layers));
            total += layer.Pixels.Length;
        }
        if (total > int.MaxValue || (ulong)total > storageLimit)
            throw new ArgumentException("Combined UI pixels exceed the storage buffer limit.", nameof(layers));

        uiActive = false;
        bool resize = uiPixels.Size != (ulong)total;
        if (resize)
        {
            Release(ref uiPixels);
            uiPixels = NewBuffer((ulong)total, BufferUsageFlags.StorageBufferBit);
        }
        int offset = 0, previousOffset = 0;
        for (int i = 0; i < layers.Length; ++i)
        {
            var layer = layers[i];
            var old = uiLayers[i];
            if (resize || offset != previousOffset || !layer.Pixels.Equals(old.Pixels) || layer.Revision != old.Revision)
                layer.Pixels.Span.CopyTo(new Span<byte>((byte*)uiPixels.Address + offset, layer.Pixels.Length));
            previousOffset += old.Pixels.Length;
            offset += layer.Pixels.Length;
            uiLayers[i] = layer;
        }
        Array.Clear(uiLayers, layers.Length, MaxUiSurfaces - layers.Length);
        uiCount = layers.Length;
    }

    public void SetUiSurfacePose(Matrix4x4 world, Vector2 size, bool doubleSided = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ValidatePose(world, size);
        uiActive = false;
        uiLayers[0] = uiLayers[0] with { World = world, Size = size, DoubleSided = doubleSided };
    }

    public void ClearUiSurface()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        uiActive = false;
        uiCount = 0;
        Array.Clear(uiLayers);
        if (uiPixels.Size != 0) Release(ref uiPixels);
        if (uiMask.Size != 0) Release(ref uiMask);
    }

    public bool UiVisibleAt(Vector2 viewportUv) => UiSurfaceAt(viewportUv) >= 0;

    /// <summary>Zero-based frontmost nontransparent panel in the last draw, or -1.</summary>
    public int UiSurfaceAt(Vector2 viewportUv)
    {
        if (!uiActive || disposed || !(viewportUv.X is >= 0 and < 1 && viewportUv.Y is >= 0 and < 1)) return -1;
        int x = (int)(viewportUv.X * width) - uiLeft, y = (int)(viewportUv.Y * height) - uiTop;
        return (uint)x < uiWidth && (uint)y < uiHeight ? (int)((uint*)uiMask.Address)[y * uiWidth + x] - 1 : -1;
    }

    private static void IncludeUiBounds(Matrix4x4 transform, Vector2 uiSize, ref Vector2 min, ref Vector2 max)
    {
        for (int i = 0; i < 4; i++)
        {
            var corner = new Vector4(((i & 1) - .5f) * uiSize.X, ((i >> 1) - .5f) * uiSize.Y, 0, 1);
            var clip = Vector4.Transform(corner, transform);
            if (clip.W <= 0) { min = Vector2.Zero; max = Vector2.One; break; }
            var uv = new Vector2(.5f + .5f * clip.X / clip.W, .5f - .5f * clip.Y / clip.W);
            min = Vector2.Min(min, uv);
            max = Vector2.Max(max, uv);
        }
    }

    private void PrepareUi(Matrix4x4 camera, bool preview)
    {
        uiActive = false;
        if (preview || uiCount == 0 || output.Size > storageLimit) return;
        if (uiLayout.Handle == 0) CreateUiPipeline();
        // std140: bounds, count, then 96 bytes per panel. Keep in sync with ui.comp.
        var header = (int*)uiUniforms.Address;
        Vector2 min = Vector2.One, max = Vector2.Zero;
        int offset = 0, count = 0;
        for (int i = 0; i < uiCount; i++)
        {
            var layer = uiLayers[i];
            var transform = layer.World * camera;
            if (Matrix4x4.Invert(transform, out var inverse))
            {
                IncludeUiBounds(transform, layer.Size, ref min, ref max);
                var data = header + 8 + 24 * count++;
                *(Matrix4x4*)data = inverse;
                *(Vector4*)(data + 16) = new(layer.Size, layer.Width, layer.Height);
                data[20] = offset;
                data[21] = i + 1;
                data[22] = layer.DoubleSided ? 1 : 0;
            }
            offset += layer.Pixels.Length / 4;
        }
        uiLeft = (int)(Math.Max(0, min.X) * width);
        uiTop = (int)(Math.Max(0, min.Y) * height);
        uiWidth = (int)MathF.Ceiling(Math.Min(1, max.X) * width) - uiLeft;
        uiHeight = (int)MathF.Ceiling(Math.Min(1, max.Y) * height) - uiTop;
        if (uiWidth <= 0 || uiHeight <= 0) return;
        header[0] = uiLeft;
        header[1] = uiTop;
        header[2] = uiWidth;
        header[3] = uiHeight;
        header[4] = count;
        ulong bytes = (ulong)uiWidth * (ulong)uiHeight * 4;
        if (uiMask.Size < bytes)
        {
            Release(ref uiMask);
            uiMask = NewBuffer(Math.Min(storageLimit, BitOperations.RoundUpToPowerOf2(bytes)), BufferUsageFlags.StorageBufferBit);
        }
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
        Array.Clear(uiLayers);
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
        uiUniforms = NewBuffer(32 + 96 * MaxUiSurfaces, BufferUsageFlags.UniformBufferBit);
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
