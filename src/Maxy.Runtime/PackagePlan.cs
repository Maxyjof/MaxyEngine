using System.Reflection.Metadata;
using Maxy.Rendering;
using System.Reflection.PortableExecutable;
using System.Text.Json.Serialization;

namespace Maxy.Runtime;

[JsonConverter(typeof(JsonStringEnumConverter<PackageMode>))]
public enum PackageMode { Auto, Enabled, Disabled }
public sealed record PackageSettings(PackageMode Network = PackageMode.Auto, bool WebDebug = false,
    bool ApiOnly = false, bool? Maps = null, bool? Prefabs = null, bool? RealtimeGI = null,
    bool? ScreenGI = null, bool? SoftwareReflections = null, bool? HardwareReflections = null,
    bool? VirtualGeometry = null);

/// <summary>Resolve from the binaries that will ship. Editor SDK references alone are not dependencies.</summary>
public sealed record PackagePlan(bool Network, bool WebDebug, string Reason)
{
    public string Variant => (Network, WebDebug) switch
    {
        (true, true) => "NetworkWeb", (true, false) => "Network", (false, true) => "Web", _ => "Core"
    };

    public bool Browser { get; init; }
    public bool Maps { get; init; }
    public bool Prefabs { get; init; }
    public string[] Assets { get; init; } = [];

    public static PackagePlan Resolve(GameProject project, Document scene, PackageSettings settings, LightingSettings? lighting = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.Network)) throw new InvalidDataException("未知的联机包设置。");
        var light = lighting ?? BuildSettings.Load(project.Root).Lighting;
        bool maps = settings.Maps ?? ExtraMaps(project).Any();
        bool prefabs = settings.Prefabs ?? PrefabFiles(project.Root).Length > 0;
        var cause = RequiredBy(project, scene, maps, prefabs);
        return Compose(settings, light, maps, prefabs, cause);
    }

    internal static PackagePlan Compose(PackageSettings settings, LightingSettings light, bool maps, bool prefabs, string? cause)
    {
        if (cause != null && settings.Network == PackageMode.Disabled)
            throw new InvalidDataException($"{cause} 需要联机包。请选择自动或启用，或移除相关依赖后重新编译。");
        List<string> files = [];
        void Add(bool include, IReadOnlyList<string> pack)
        {
            if (include) files.AddRange(pack.Select(name => "Shaders/" + name));
        }
        bool gi = settings.RealtimeGI ?? (light.RealtimeGI || settings.ScreenGI == true);
        if (!gi && settings.ScreenGI == true) throw new InvalidDataException("屏幕空间 GI 需要实时 GI。");
        Add(gi, ShaderPacks.RealtimeGI);
        Add(gi && (settings.ScreenGI ?? light.ScreenGI), ShaderPacks.ScreenGI);
        Add(settings.VirtualGeometry ?? light.VirtualGeometry, ShaderPacks.VirtualGeometry);
        Add(settings.SoftwareReflections ?? light.Reflections, ShaderPacks.SoftwareReflections);
        Add(settings.HardwareReflections ?? (light.Reflections && light.HardwareRayTracing), ShaderPacks.HardwareReflections);
        bool browser = settings.WebDebug && !settings.ApiOnly;
        if (browser) files.Add("DebugWeb/index.html");
        return new(settings.Network == PackageMode.Enabled || cause != null, settings.WebDebug,
            cause ?? (settings.Network == PackageMode.Enabled ? "已手动启用联机" : "未检测到联机依赖"))
        {
            Maps = maps, Prefabs = prefabs, Browser = browser, Assets = files.ToArray()
        };
    }

    static string? RequiredBy(GameProject project, Document scene, bool maps, bool prefabs)
    {
        if (scene.Items.FirstOrDefault(n => n.Network != null) is { } node)
            return $"场景对象「{node.Name}」";
        if (prefabs) return "网络预制体";
        if (maps) return "场景轮换";
        Modules(project, out var usesNetwork);
        if (usesNetwork.FirstOrDefault() is { } name) return $"程序集 {name}.dll";
        return null;
    }

    internal static IEnumerable<string> ExtraMaps(GameProject project) =>
        Directory.EnumerateFiles(project.Root, "*.scene", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(file => !file.Equals(project.ScenePath, StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(file).Equals("Main.scene", StringComparison.OrdinalIgnoreCase));

    internal static string[] PrefabFiles(string root)
    {
        var path = Path.Combine(root, "NetworkPrefabs");
        if (!Directory.Exists(path)) return [];
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("网络预制体目录不能是链接。");
        return Directory.GetFiles(path, "*.prefab", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint });
    }

    internal static IReadOnlyCollection<string> Modules(GameProject project, out HashSet<string> usesNetwork)
    {
        var bin = Path.Combine(project.Root, "Bin");
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        usesNetwork = new(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>(project.NativeBindings.Prepend(project.ModuleName));
        while (pending.TryDequeue(out var name))
        {
            if (!found.Add(name)) continue;
            if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.Contains(':'))
                throw new InvalidDataException("程序集名称无效。");
            var path = Path.Combine(bin, name + ".dll");
            if (!File.Exists(path)) throw new FileNotFoundException($"缺少 Bin/{name}.dll，请重新编译项目。");
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"程序集不能是链接文件。{name}");
            using var file = File.OpenRead(path);
            using var pe = new PEReader(file);
            if (!pe.HasMetadata) continue;
            var metadata = pe.GetMetadataReader();
            foreach (var handle in metadata.AssemblyReferences)
            {
                var reference = metadata.GetString(metadata.GetAssemblyReference(handle).Name);
                if (reference is "Maxy.Networking" or "Maxy.Networking.Runtime" or "LiteNetLib")
                {
                    usesNetwork.Add(name);
                    continue;
                }
                if (reference is "Maxy.Runtime" or "Maxy.Core" or "Maxy.Graphics.Vulkan" ||
                    reference.StartsWith("Silk.NET.", StringComparison.Ordinal)) continue;
                if (File.Exists(Path.Combine(bin, reference + ".dll"))) pending.Enqueue(reference);
            }
            if (name.Equals("JoltPhysicsSharp", StringComparison.OrdinalIgnoreCase)) pending.Enqueue("joltc");
        }
        return found;
    }
}
