using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    private KhrAccelerationStructure? rayExtension;
    private uint rayScratchAlignment;

    /// <summary>True when this device has enabled inline ray queries and acceleration structures.</summary>
    public bool SupportsRayQuery => rayExtension != null;

    // The create info is copied by value so a rejected optional feature never leaks into the baseline path.
    private bool TryCreateRayDevice(DeviceCreateInfo create)
    {
        string[] extensions = ["VK_KHR_acceleration_structure", "VK_KHR_ray_query", "VK_KHR_deferred_host_operations"];
        foreach (string name in extensions)
            if (!vk.IsDeviceExtensionPresent(gpu, name)) return false;

        PhysicalDeviceRayQueryFeaturesKHR query = new() { SType = StructureType.PhysicalDeviceRayQueryFeaturesKhr };
        PhysicalDeviceAccelerationStructureFeaturesKHR acceleration = new()
        {
            SType = StructureType.PhysicalDeviceAccelerationStructureFeaturesKhr, PNext = &query
        };
        PhysicalDeviceBufferDeviceAddressFeatures address = new()
        {
            SType = StructureType.PhysicalDeviceBufferDeviceAddressFeatures, PNext = &acceleration
        };
        PhysicalDeviceFeatures2 features = new() { SType = StructureType.PhysicalDeviceFeatures2, PNext = &address };
        vk.GetPhysicalDeviceFeatures2(gpu, &features);
        if (!query.RayQuery || !acceleration.AccelerationStructure || !address.BufferDeviceAddress) return false;

        PhysicalDeviceAccelerationStructurePropertiesKHR limits = new()
        {
            SType = StructureType.PhysicalDeviceAccelerationStructurePropertiesKhr
        };
        PhysicalDeviceProperties2 properties = new() { SType = StructureType.PhysicalDeviceProperties2, PNext = &limits };
        vk.GetPhysicalDeviceProperties2(gpu, &properties);
        rayScratchAlignment = limits.MinAccelerationStructureScratchOffsetAlignment;

        // Enable only the required subset, in particular no capture/replay, host builds or indirect builds.
        address = new() { SType = address.SType, PNext = &acceleration, BufferDeviceAddress = true };
        acceleration = new() { SType = acceleration.SType, PNext = &query, AccelerationStructure = true };
        query.PNext = create.PNext;
        create.PNext = &address;
        create.EnabledExtensionCount = (uint)extensions.Length;
        var names = stackalloc byte*[extensions.Length];
        int count = 0;
        try
        {
            for (; count < extensions.Length; count++)
                names[count] = (byte*)Marshal.StringToCoTaskMemUTF8(extensions[count]);
            create.PpEnabledExtensionNames = names;
            var result = vk.CreateDevice(gpu, in create, null, out var enabled);
            if (result is Result.ErrorExtensionNotPresent or Result.ErrorFeatureNotPresent or Result.ErrorInitializationFailed)
                return false;
            Check(result);
            device = enabled;
        }
        finally
        {
            for (int i = 0; i < count; i++) Marshal.FreeCoTaskMem((nint)names[i]);
        }

        vk.CurrentDevice = device;
        vk.TryGetDeviceExtension(instance, device, out rayExtension);
        return true;
    }
}
