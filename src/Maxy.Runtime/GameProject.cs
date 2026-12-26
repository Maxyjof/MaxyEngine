using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace Maxy.Runtime;

/// <summary>Opening a project executes its trusted C# module. This context isolates dependencies, not permissions.</summary>
public sealed class GameProject : IDisposable
{
    internal sealed record Metadata(string Name, string Module, string Scene, string[]? NativeBindings = null);
    // Native callback stubs must keep their managed binding assembly alive for the process lifetime.
    // Cache only that dependency context. Game code still lives in a collectible context.
    static readonly Dictionary<string, Plugin> NativeContexts = new(StringComparer.OrdinalIgnoreCase);
    sealed class Plugin(string folder, string[]? bindings) : AssemblyLoadContext(isCollectible: bindings != null)
    {
        protected override Assembly? Load(AssemblyName assembly)
        {
            string name = assembly.Name!;
            if (name is "Maxy.Runtime" or "Maxy.Core" or "Maxy.Graphics.Vulkan" or "Maxy.Networking" or "Maxy.Networking.Runtime" or "LiteNetLib" || name.StartsWith("Silk.NET.")) return null;
            string path = Path.Combine(folder, name + ".dll");
            if (!File.Exists(path)) return null;
            if (bindings?.Contains(name) == true)
            {
                lock (NativeContexts)
                {
                    if (!NativeContexts.TryGetValue(folder, out var context))
                        NativeContexts.Add(folder, context = new Plugin(folder, null));
                    return context.LoadFromAssemblyPath(path);
                }
            }
            return LoadFromAssemblyPath(path);
        }
        protected override nint LoadUnmanagedDll(string name)
        {
            string path = Path.Combine(folder, Path.GetFileName(name));
            if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) path += ".dll";
            return File.Exists(path) ? LoadUnmanagedDllFromPath(path) : 0;
        }
    }
    readonly Plugin? plugin;
    public string[] NativeBindings { get; }
    public string Manifest { get; }
    public string Root { get; }
    public string Name { get; }
    public string ModuleName { get; }
    public string ScenePath { get; }
    public Document Scene { get; }
    public IGameModule Module { get; }
    static string Resolve(string manifest) => Path.GetFullPath(Directory.Exists(manifest) ? Path.Combine(manifest, "Game.maxy") : manifest);
    public static GameProject Open(string manifest) => new(Resolve(manifest));
    // Statically linked hosts select the module at compile time. No plugin path or assembly scan.
    public static GameProject OpenStatic<T>(string manifest, string moduleName) where T : IGameModule, IBehaviourProvider, new()
        => new(Resolve(manifest), moduleName, static () => new T());
    GameProject(string manifest, string? expected = null, Func<IGameModule>? factory = null)
    {
        Manifest = manifest;
        Root = Path.GetDirectoryName(manifest)!;
        var data = JsonSerializer.Deserialize(File.ReadAllText(manifest), ProjectJson.Default.Metadata);
        if (data == null || string.IsNullOrWhiteSpace(data.Name) || string.IsNullOrWhiteSpace(data.Module) ||
           !data.Module.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '-') ||
           string.IsNullOrWhiteSpace(data.Scene) || Path.GetFileName(data.Scene) != data.Scene || !data.Scene.EndsWith(".scene", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("无效的项目清单");
        Name = data.Name;
        ModuleName = data.Module;
        ScenePath = Path.Combine(Root, data.Scene);

        NativeBindings = data.NativeBindings ?? [];
        if (factory != null)
        {
            if (ModuleName != expected) throw new InvalidDataException("静态宿主与项目模块不匹配");
            Module = factory();
            try { Scene = Document.Load(ScenePath, Module); Module.Validate(Scene); }
            catch { Dispose(); throw; }
            return;
        }
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported) throw new NotSupportedException("请使用静态游戏入口");
        string folder = Path.Combine(Root, "Bin");
        var dll = Path.Combine(folder, ModuleName + ".dll");
        if (!File.Exists(dll)) throw new FileNotFoundException("请先将项目模块发布到 Bin 目录", dll);

        plugin = new Plugin(folder, NativeBindings);
        try
        {
            // Editor rebuilds must be able to replace the DLL on Windows while a session is alive.
            using var image = new MemoryStream(File.ReadAllBytes(dll), writable: false);
            var type = plugin.LoadFromStream(image).GetExportedTypes().Single(t => !t.IsAbstract && typeof(IGameModule).IsAssignableFrom(t));
            Module = (IGameModule)Activator.CreateInstance(type)!;
            Scene = Document.Load(ScenePath, Module);
            Module.Validate(Scene);
        }
        catch { Dispose(); throw; }
    }
    bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Module?.Dispose(); } finally { plugin?.Unload(); }
    }
}
