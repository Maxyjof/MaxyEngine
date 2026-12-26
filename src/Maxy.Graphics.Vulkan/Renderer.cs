using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;


namespace Maxy.Rendering;

public readonly record struct Vertex(Vector3 Position, Vector3 Color, float Metallic = 0,
    float Roughness = .7f, Vector3 Normal = default);

/// <summary>An immutable world-space snapshot reusable across camera and lighting edits.</summary>
public sealed class StaticMesh(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<ObjectMotion> objects = default)
{
    internal readonly Vertex[] Data = vertices.ToArray();
    internal readonly ObjectMotion[] Objects = objects.ToArray();
    public int VertexCount => Data.Length;
}

/// <summary>One Vulkan 1.3 offscreen renderer. Calls and disposal must be serialized on the owner thread.</summary>
public sealed unsafe partial class Renderer : IDisposable
{
    private const int ShadowSize = 1536;
    private const Format Bgra = Format.B8G8R8A8Unorm;
    private const Format Depth = Format.D32Sfloat;
    private readonly Vk vk = Vk.GetApi();
    private Instance instance;
    private PhysicalDevice gpu;
    private Device device;
    private Queue queue;
    private CommandPool pool;
    private CommandBuffer cmd;
    private Fence fence;
    private QueryPool timestamps;
    private ulong timestampMask;
    private double tickMilliseconds;
    private PhysicalDeviceMemoryProperties heaps;
    private PipelineLayout layout;
    private Pipeline worldPipeline, lightPipeline, gridPipeline;
    private DescriptorSetLayout setLayout;
    private DescriptorPool descriptors;
    private DescriptorSet set;
    private Sampler sampler;
    private HostBuffer vertices, uniforms, output;
    private StaticMesh? uploadedMesh;
    private Texture lightMap, color, depth;
    private int width, height;
    private bool disposed;
    public string Adapter { get; private set; } = "";
    /// <summary>Last GPU render interval, including shadow and optional grid, excluding readback. Null if unavailable.</summary>
    public double? GpuMilliseconds { get; private set; }
    /// <summary>Distance between minor lines in world units. Major lines repeat every ten cells.</summary>
    public float GridSpacing
    {
        get;
        set => field = float.IsFinite(value) ? Math.Clamp(value, .001f, 1000f) : 1f;
    } = 1;
    private bool supportsCompute;

    /// <summary>Sum of live VkDeviceMemory allocations, including mapped host-visible buffers.
    /// Excludes driver-internal allocations and managed scene data.</summary>
    public ulong AllocatedBytes { get; private set; }

    private struct HostBuffer
    {
        public Buffer Handle;
        public DeviceMemory Memory;
        public ulong AllocationBytes;
        public void* Address;
        public ulong Size;
    }

    private struct Texture
    {
        public Image Image;
        public DeviceMemory Memory;
        public ulong AllocationBytes;
        public ImageView View;
        public ImageSubresourceRange Range;
    }

    private static void Check(Result result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? operation = null)
    {
        if (result != Result.Success) throw new InvalidOperationException($"{operation}: {result}");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleExW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool GetModuleHandleEx(uint flags, string name, out nint module);

    public Renderer() : this(allowRayQuery: true) { }

    public Renderer(bool allowRayQuery) : this(allowRayQuery, Environment.GetEnvironmentVariable("MAXY_VULKAN_DEVICE")) { }

    /// <summary>Select a compatible adapter by case-insensitive name fragment. Empty selects the best device.</summary>
    public Renderer(bool allowRayQuery, string? deviceName)
    {
        try
        {
            ApplicationInfo app = new() { SType = StructureType.ApplicationInfo, ApiVersion = Vk.Version13 };
            InstanceCreateInfo create = new() { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &app };
            Check(vk.CreateInstance(in create, null, out instance));
            vk.CurrentInstance = instance;
            uint family = 0;
            int best = -1;
            var filter = deviceName?.Trim() ?? "";
            var detected = new List<string>();
            foreach (var candidate in vk.GetPhysicalDevices(instance))
            {
                vk.GetPhysicalDeviceProperties(candidate, out var properties);
                var name = Marshal.PtrToStringUTF8((nint)properties.DeviceName) ?? "Vulkan";
                // Windows NVIDIA 560.94 can leave a worker executing inside the unloaded ICD
                // after vkDestroyInstance. Pin only that already-loaded driver for this process.
                if (OperatingSystem.IsWindows() && properties.VendorID == 0x10de &&
                    (properties.DriverVersion >> 22) == 560 && ((properties.DriverVersion >> 14) & 255) == 94)
                    _ = GetModuleHandleEx(1 /* GET_MODULE_HANDLE_EX_FLAG_PIN */, "nvoglv64.dll", out _);
                detected.Add(name);
                if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                if (properties.ApiVersion < Vk.Version13) continue;
                PhysicalDeviceVulkan13Features f13 = new() { SType = StructureType.PhysicalDeviceVulkan13Features };
                PhysicalDeviceFeatures2 features = new() { SType = StructureType.PhysicalDeviceFeatures2, PNext = &f13 };
                vk.GetPhysicalDeviceFeatures2(candidate, &features);
                if (!f13.DynamicRendering) continue;
                vk.GetPhysicalDeviceFormatProperties(candidate, Depth, out var formats);
                const FormatFeatureFlags need = FormatFeatureFlags.DepthStencilAttachmentBit | FormatFeatureFlags.SampledImageBit;
                if ((formats.OptimalTilingFeatures & need) != need) continue;
                uint total;
                vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &total, null);
                var families = new QueueFamilyProperties[total];
                fixed (QueueFamilyProperties* ptr = families) vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &total, ptr);
                var score = properties.DeviceType switch
                {
                    PhysicalDeviceType.DiscreteGpu => 3,
                    PhysicalDeviceType.IntegratedGpu => 2,
                    _ => 1
                };
                for (int i = 0; i < families.Length; i++)
                {
                    var priorityScore = score * 2 + ((families[i].QueueFlags & QueueFlags.ComputeBit) != 0 ? 1 : 0);
                    if (priorityScore <= best || (families[i].QueueFlags & QueueFlags.GraphicsBit) == 0) continue;
                    best = priorityScore;
                    gpu = candidate;
                    geometryDrawLimit = features.Features.MultiDrawIndirect ? properties.Limits.MaxDrawIndirectCount : 1;
                    storageLimit = properties.Limits.MaxStorageBufferRange;
                    Adapter = name;
                    family = (uint)i;
                    supportsCompute = (families[i].QueueFlags & QueueFlags.ComputeBit) != 0;
                    var bits = families[i].TimestampValidBits;
                    timestampMask = bits is > 0 and <= 64 ? ulong.MaxValue >> (64 - (int)bits) : 0;
                    tickMilliseconds = properties.Limits.TimestampPeriod / 1_000_000d;
                }
            }
            if (best < 0) throw new NotSupportedException(
                $"Maxy needs Vulkan 1.3 with dynamic rendering and sampled D32 depth. " +
                $"Device filter '{filter}', detected [{string.Join(", ", detected)}].");
            vk.GetPhysicalDeviceMemoryProperties(gpu, out heaps);
            float priority = 1;
            DeviceQueueCreateInfo q = new() { SType = StructureType.DeviceQueueCreateInfo, QueueCount = 1, QueueFamilyIndex = family, PQueuePriorities = &priority };
            PhysicalDeviceVulkan13Features required = new() { SType = StructureType.PhysicalDeviceVulkan13Features, DynamicRendering = true };
            PhysicalDeviceFeatures enabled = new() { MultiDrawIndirect = geometryDrawLimit > 1 };
            DeviceCreateInfo dc = new() { SType = StructureType.DeviceCreateInfo, PEnabledFeatures = &enabled, PNext = &required, PQueueCreateInfos = &q, QueueCreateInfoCount = 1 };
            if (!allowRayQuery || !hasHardwareShader || !supportsCompute || !TryCreateRayDevice(dc))
                Check(vk.CreateDevice(gpu, in dc, null, out device));
            vk.CurrentDevice = device;
            vk.GetDeviceQueue(device, family, 0, out queue);
            CommandPoolCreateInfo pc = new() { SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = family, Flags = CommandPoolCreateFlags.TransientBit };
            Check(vk.CreateCommandPool(device, in pc, null, out pool));
            CommandBufferAllocateInfo ac = new() { SType = StructureType.CommandBufferAllocateInfo, CommandPool = pool, CommandBufferCount = 1, Level = CommandBufferLevel.Primary };
            Check(vk.AllocateCommandBuffers(device, in ac, out cmd));
            FenceCreateInfo fc = new() { SType = StructureType.FenceCreateInfo };
            Check(vk.CreateFence(device, in fc, null, out fence));
            if (timestampMask != 0 && tickMilliseconds > 0 && double.IsFinite(tickMilliseconds))
            {
                QueryPoolCreateInfo qc = new() { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = 2 };
                if (vk.CreateQueryPool(device, in qc, null, out var queries) == Result.Success) timestamps = queries;
            }
            uniforms = NewBuffer(UniformBytes, BufferUsageFlags.UniformBufferBit);
            lightMap = NewTexture(ShadowSize, ShadowSize, true, true);
            SetupBindings();
            fallback = NewBuffer(64, BufferUsageFlags.StorageBufferBit);
            BindStorage(fallback, fallback);
            skyPipeline = NewPipeline(false, sky: true);
            worldPipeline = NewPipeline(false);
            lightPipeline = NewPipeline(true);
        }
        catch { Dispose(); throw; }
    }

    private DeviceMemory Allocate(MemoryRequirements req, MemoryPropertyFlags flags, bool deviceAddress = false)
    {
        for (uint i = 0; i < heaps.MemoryTypeCount; i++)
        {
            if ((req.MemoryTypeBits & (1u << (int)i)) == 0 || (heaps.MemoryTypes[(int)i].PropertyFlags & flags) != flags) continue;
            MemoryAllocateInfo ai = new() { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = i };
            MemoryAllocateFlagsInfo address = new() { SType = StructureType.MemoryAllocateFlagsInfo, Flags = MemoryAllocateFlags.DeviceAddressBit };
            if (deviceAddress) ai.PNext = &address;
            Check(vk.AllocateMemory(device, in ai, null, out var memory));
            AllocatedBytes += req.Size;
            return memory;
        }
        throw new NotSupportedException("No memory type for " + flags);
    }

    private HostBuffer NewBuffer(ulong bytes, BufferUsageFlags usage, bool local = false)
    {
        HostBuffer b = new() { Size = bytes };
        try
        {
            BufferCreateInfo ci = new() { SType = StructureType.BufferCreateInfo, Size = bytes, Usage = usage };
            Check(vk.CreateBuffer(device, in ci, null, out b.Handle));
            vk.GetBufferMemoryRequirements(device, b.Handle, out var req);
            const MemoryPropertyFlags mapped = MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit;
            var preferred = local ? MemoryPropertyFlags.DeviceLocalBit : mapped | (usage switch
            {
                BufferUsageFlags.TransferDstBit | BufferUsageFlags.StorageBufferBit or
                BufferUsageFlags.IndirectBufferBit | BufferUsageFlags.StorageBufferBit => MemoryPropertyFlags.HostCachedBit,
                BufferUsageFlags.StorageBufferBit => MemoryPropertyFlags.DeviceLocalBit,
                _ => 0
            });
            bool address = (usage & BufferUsageFlags.ShaderDeviceAddressBit) != 0;
            try { b.Memory = Allocate(req, preferred, address); }
            catch (NotSupportedException) when (preferred != mapped) { b.Memory = Allocate(req, mapped, address); }
            b.AllocationBytes = req.Size;
            Check(vk.BindBufferMemory(device, b.Handle, b.Memory, 0));
            if (!local) Check(vk.MapMemory(device, b.Memory, 0, bytes, 0, &b.Address));
            return b;
        }
        catch { Release(ref b); throw; }
    }

    private Texture NewTexture(uint w, uint h, bool z, bool sampled = false)
    {
        Texture t = new();
        try
        {
            ImageCreateInfo ci = new()
            {
                SType = StructureType.ImageCreateInfo,
                ImageType = ImageType.Type2D,
                Extent = new(w, h, 1),
                Format = z ? Depth : Bgra,
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = SampleCountFlags.Count1Bit,
                Usage = (z ? ImageUsageFlags.DepthStencilAttachmentBit : ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit) |
                      (sampled ? ImageUsageFlags.SampledBit : 0)
            };
            Check(vk.CreateImage(device, in ci, null, out t.Image));
            vk.GetImageMemoryRequirements(device, t.Image, out var req);
            t.Memory = Allocate(req, MemoryPropertyFlags.DeviceLocalBit);
            t.AllocationBytes = req.Size;
            Check(vk.BindImageMemory(device, t.Image, t.Memory, 0));
            t.Range = new(z ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit, 0, 1, 0, 1);
            ImageViewCreateInfo vi = new()
            {
                SType = StructureType.ImageViewCreateInfo,
                Image = t.Image,
                Format = ci.Format,
                ViewType = ImageViewType.Type2D,
                SubresourceRange = t.Range
            };
            Check(vk.CreateImageView(device, in vi, null, out t.View));
            return t;
        }
        catch { Release(ref t); throw; }
    }

    private void Release(ref HostBuffer b)
    {
        if (b.Address != null) vk.UnmapMemory(device, b.Memory);
        vk.DestroyBuffer(device, b.Handle, null);
        vk.FreeMemory(device, b.Memory, null);
        AllocatedBytes -= b.AllocationBytes;
        b = default;
    }
    private void Release(ref Texture t)
    {
        vk.DestroyImageView(device, t.View, null);
        vk.DestroyImage(device, t.Image, null);
        vk.FreeMemory(device, t.Memory, null);
        AllocatedBytes -= t.AllocationBytes;
        t = default;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (device.Handle != 0)
        {
            vk.DeviceWaitIdle(device);
            DisposeGeometry();
            DisposeReflections();
            DisposeScreen();
            DisposeUi();
            vk.DestroyCommandPool(device, pool, null);
            vk.DestroyFence(device, fence, null);
            vk.DestroyQueryPool(device, timestamps, null);
            vk.DestroyPipeline(device, skyPipeline, null);
            vk.DestroyPipeline(device, probePipeline, null);
            Release(ref fallback); Release(ref voxels); Release(ref probes);
            vk.DestroyPipeline(device, gridPipeline, null);
            vk.DestroyPipeline(device, worldPipeline, null);
            vk.DestroyPipeline(device, inspectionPipeline, null);
            vk.DestroyPipeline(device, lightPipeline, null);
            vk.DestroyPipelineLayout(device, layout, null);
            vk.DestroyDescriptorPool(device, descriptors, null);
            vk.DestroyDescriptorSetLayout(device, setLayout, null);
            vk.DestroySampler(device, sampler, null);
            Release(ref vertices); Release(ref uniforms); Release(ref output);
            Release(ref color); Release(ref depth); Release(ref lightMap);
            vk.DestroyDevice(device, null);
        }
        if (instance.Handle != 0) vk.DestroyInstance(instance, null);
        vk.Dispose();
    }
    private void Barrier(Texture texture, ImageLayout before, ImageLayout after,
        PipelineStageFlags src, PipelineStageFlags dst, AccessFlags writes, AccessFlags reads)
    {
        ImageMemoryBarrier barrier = new()
        {
            SType = StructureType.ImageMemoryBarrier,
            Image = texture.Image,
            OldLayout = before,
            NewLayout = after,
            SubresourceRange = texture.Range,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            SrcAccessMask = writes,
            DstAccessMask = reads
        };
        vk.CmdPipelineBarrier(cmd, src, dst, 0, 0, null, 0, null, 1, &barrier);
    }

    private void Pass(bool shadow, uint count, bool preview, bool transparent = false, bool grid = false)
    {
        var w = shadow ? ShadowSize : width;
        var h = shadow ? ShadowSize : height;
        var region = new Rect2D(new Offset2D(0, 0), new Extent2D((uint)w, (uint)h));
        var viewport = new Viewport(0, h, w, -h, 0, 1);
        RenderingAttachmentInfo z = new()
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = shadow ? lightMap.View : depth.View,
            ImageLayout = ImageLayout.DepthStencilAttachmentOptimal,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = shadow || screenActive || uiActive ? AttachmentStoreOp.Store : AttachmentStoreOp.DontCare,
            ClearValue = new() { DepthStencil = new(1, 0) }
        };
        RenderingAttachmentInfo rgb = new()
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = color.View,
            ImageLayout = ImageLayout.ColorAttachmentOptimal,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.Store,
            ClearValue = new() { Color = transparent ? new(0f, 0f, 0f, 0f) : inspecting ? new(.090f, .105f, .135f, 1f) : preview ? new(.155f, .17f, .21f, 1f) : new(.70f, .82f, .91f, 1f) }
        };
        RenderingInfo info = new()
        {
            SType = StructureType.RenderingInfo,
            LayerCount = 1,
            RenderArea = region,
            ColorAttachmentCount = shadow ? 0u : 1u,
            PColorAttachments = &rgb,
            PDepthAttachment = &z
        };
        vk.CmdBeginRendering(cmd, in info);
        vk.CmdSetViewport(cmd, 0, 1, in viewport);
        vk.CmdSetScissor(cmd, 0, 1, in region);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, shadow ? lightPipeline : inspecting ? inspectionPipeline : activeWorldPipeline);
        if (!shadow && inspecting) BindInspection();
        if (!shadow && Geometry.Active) geometryDraws = DrawGeometry(meshlets.Length);
        else if (count != 0) vk.CmdDraw(cmd, count, 1, 0, 0);
        if (!shadow && !transparent && !preview && !inspecting)
        {
            vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, skyPipeline);
            vk.CmdDraw(cmd, 3, 1, 0, 0);
        }
        if (grid)
        {
            vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, gridPipeline);
            vk.CmdDraw(cmd, 6, 16 * 16, 0, 0);
        }
        vk.CmdEndRendering(cmd);
    }

    public void Draw(ReadOnlySpan<Vertex> mesh, Matrix4x4 camera, float distance, bool grid, int w, int h, nint dest, int pitch)
        => Draw(mesh, camera, distance, grid, w, h, dest, pitch, false);

    public void Draw(ReadOnlySpan<Vertex> mesh, Matrix4x4 camera, float distance, bool grid, int w, int h, nint dest, int pitch, bool transparent)
        => DrawFrame(mesh, null, camera, distance, grid, w, h, dest, pitch, transparent);

    public void Draw(StaticMesh mesh, Matrix4x4 camera, float distance, bool grid, int w, int h, nint dest, int pitch)
        => DrawFrame(mesh.Data, mesh, camera, distance, grid, w, h, dest, pitch, false, mesh.Objects);

    public void Draw(ReadOnlySpan<Vertex> mesh, ReadOnlySpan<ObjectMotion> objects, Matrix4x4 camera,
        float distance, bool grid, int w, int h, nint dest, int pitch)
        => DrawFrame(mesh, null, camera, distance, grid, w, h, dest, pitch, false, objects);

    private void DrawFrame(ReadOnlySpan<Vertex> mesh, StaticMesh? snapshot, Matrix4x4 camera, float distance,
        bool grid, int w, int h, nint dest, int pitch, bool transparent, ReadOnlySpan<ObjectMotion> objects = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384 || pitch < w * 4 || dest == 0) throw new ArgumentException("Invalid BGRA output surface");
        if (w != width || h != height)
        {
            ReleaseScreenBuffers();
            Release(ref color); Release(ref depth); Release(ref output);
            width = height = 0;
            color = NewTexture((uint)w, (uint)h, false, true);
            depth = NewTexture((uint)w, (uint)h, true, true);
            output = NewBuffer((ulong)w * (ulong)h * 4, BufferUsageFlags.TransferDstBit | BufferUsageFlags.StorageBufferBit);
            width = w; height = h;
        }
        Lighting.Validate();
        bool preview = distance < 0 || transparent;
        inspecting = !preview && GeometryView != GeometryView.Shaded;
        bool fullStream = PrepareGeometry(mesh, snapshot, preview);
        ulong bytes = fullStream ? (ulong)mesh.Length * (ulong)sizeof(Vertex) : 0;
        if (vertices.Size < bytes)
        {
            Release(ref vertices);
            vertices = NewBuffer(BitOperations.RoundUpToPowerOf2(Math.Max(65536UL, bytes)),
                BufferUsageFlags.VertexBufferBit | BufferUsageFlags.StorageBufferBit |
                (SupportsRayQuery ? BufferUsageFlags.ShaderDeviceAddressBit | BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr : 0));
        }
        if (!fullStream && vertices.Size != 0) Release(ref vertices);
        if (bytes != 0 && (snapshot == null || snapshot != uploadedMesh) &&
            (!Geometry.Active || geometryChanged || !fullStreamCached))
            fixed (Vertex* src = mesh) System.Buffer.MemoryCopy(src, vertices.Address, vertices.Size, bytes);
        uploadedMesh = fullStream ? snapshot : null;
        fullStreamCached = Geometry.Active && fullStream;
        // Numerics uses row vectors. The matching transposed GLSL matrices are column-major.
        var matrices = (Matrix4x4*)uniforms.Address;
        matrices[0] = camera;
        bool updateProbes = PrepareEnvironment(mesh, camera, distance < 0 || inspecting);
        PrepareReflections(mesh, objects, preview || inspecting);
        PrepareScreen(camera, preview || inspecting);
        PrepareUi(camera, preview || inspecting);
        PrepareMotion(objects, mesh.Length);
        PrepareInspection();
        if (grid && gridPipeline.Handle == 0) gridPipeline = NewPipeline(false, true);
        Vector3 origin = default;
        if (grid && Matrix4x4.Invert(camera, out var inv) && inv.M44 != 0)
            origin = inv.Translation / inv.M44;
        *(Vector4*)(matrices + 2) = new(origin.X, Math.Abs(distance), GridSpacing, origin.Z);

        Check(vk.ResetCommandPool(device, pool, 0));
        CommandBufferBeginInfo start = new() { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
        Check(vk.BeginCommandBuffer(cmd, in start));
        if (timestamps.Handle != 0)
        {
            vk.CmdResetQueryPool(cmd, timestamps, 0, 2);
            vk.CmdWriteTimestamp(cmd, PipelineStageFlags.TopOfPipeBit, timestamps, 0);
        }
        if (Geometry.Active) RecordGeometry(meshlets.Length);
        if (UsingHardwareRayTracing) BuildRayScene();
        ulong offset = 0;
        if (bytes != 0) vk.CmdBindVertexBuffers(cmd, 0, 1, in vertices.Handle, in offset);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 1, in set, 0, null);
        const PipelineStageFlags zStages = PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        const AccessFlags zAccess = AccessFlags.DepthStencilAttachmentReadBit | AccessFlags.DepthStencilAttachmentWriteBit;
        Barrier(lightMap, ImageLayout.Undefined, ImageLayout.DepthStencilAttachmentOptimal,
            PipelineStageFlags.TopOfPipeBit, zStages, 0, zAccess);
        Barrier(depth, ImageLayout.Undefined, ImageLayout.DepthStencilAttachmentOptimal,
            PipelineStageFlags.TopOfPipeBit, zStages, 0, zAccess);
        Barrier(color, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal,
            PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.ColorAttachmentOutputBit, 0, AccessFlags.ColorAttachmentWriteBit);
        Pass(true, Lighting.Shadows && !inspecting ? (uint)mesh.Length : 0, false);
        Barrier(lightMap, ImageLayout.DepthStencilAttachmentOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
            zStages, PipelineStageFlags.FragmentShaderBit | (updateProbes ? PipelineStageFlags.ComputeShaderBit : 0),
            AccessFlags.DepthStencilAttachmentWriteBit, AccessFlags.ShaderReadBit);
        if (updateProbes) TraceProbes();
        Pass(false, (uint)mesh.Length, distance < 0, transparent, grid);
        if (screenActive) RunScreen();
        if (!uiActive && timestamps.Handle != 0)
            vk.CmdWriteTimestamp(cmd, PipelineStageFlags.BottomOfPipeBit, timestamps, 1);
        if (!screenActive)
        {
            Barrier(color, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal,
                PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit,
                AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit);
            BufferImageCopy copy = new() { ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new((uint)w, (uint)h, 1) };
            vk.CmdCopyImageToBuffer(cmd, color.Image, ImageLayout.TransferSrcOptimal, output.Handle, 1, in copy);
        }
        if (uiActive)
        {
            RunUi();
            if (timestamps.Handle != 0)
                vk.CmdWriteTimestamp(cmd, PipelineStageFlags.BottomOfPipeBit, timestamps, 1);
        }
        MemoryBarrier host = new()
        {
            SType = StructureType.MemoryBarrier, DstAccessMask = AccessFlags.HostReadBit,
            SrcAccessMask = screenActive ? AccessFlags.ShaderWriteBit : AccessFlags.TransferWriteBit
        };
        var source = screenActive ? PipelineStageFlags.ComputeShaderBit : PipelineStageFlags.TransferBit;
        if (uiActive)
        {
            source |= PipelineStageFlags.ComputeShaderBit;
            host.SrcAccessMask |= AccessFlags.ShaderWriteBit;
        }
        vk.CmdPipelineBarrier(cmd, source,
            PipelineStageFlags.HostBit, 0, 1, &host, 0, null, 0, null);
        Check(vk.EndCommandBuffer(cmd));
        var commands = cmd;
        SubmitInfo submit = new() { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &commands };
        Check(vk.ResetFences(device, 1, in fence));
        Check(vk.QueueSubmit(queue, 1, in submit, fence));
        Check(vk.WaitForFences(device, 1, in fence, true, ulong.MaxValue));
        if (Geometry.Active) ReadGeometryFeedback();
        // The existing readback fence also guarantees query completion. Do not insert an extra wait.
        GpuMilliseconds = null;
        if (timestamps.Handle != 0)
        {
            ulong* ticks = stackalloc ulong[2];
            if (vk.GetQueryPoolResults(device, timestamps, 0, 2, 2 * sizeof(ulong), ticks, sizeof(ulong), QueryResultFlags.Result64Bit) == Result.Success)
                GpuMilliseconds = (unchecked(ticks[1] - ticks[0]) & timestampMask) * tickMilliseconds;
        }
        if (pitch == w * 4) System.Buffer.MemoryCopy(output.Address, (void*)dest, output.Size, output.Size);
        else for (int y = 0; y < h; y++) System.Buffer.MemoryCopy((byte*)output.Address + y * w * 4, (byte*)dest + (nint)y * pitch, pitch, w * 4);
    }
}
