using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace Maxy.Runtime;

/// <summary>Opening a project executes its trusted C# module. This context isolates dependencies, not permissions.</summary>
public sealed class GameProject : IDisposable
{
    record Metadata(string Name, string Module, string Scene, string[]? NativeBindings = null);
    // Native callback stubs must keep their managed binding assembly alive for the process lifetime.
    // Cache only that dependency context. Game code still lives in a collectible context.
    static readonly Dictionary<string, Plugin> NativeContexts = new(StringComparer.OrdinalIgnoreCase);
    sealed class Plugin(string folder, string[]? bindings) : AssemblyLoadContext(isCollectible: bindings != null)
    {
        protected override Assembly? Load(AssemblyName assembly)
        {
            string name = assembly.Name!;
            if (name is "Maxy.Runtime" or "Maxy.Core" or "Maxy.Graphics.Vulkan" || name.StartsWith("Silk.NET.")) return null;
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
    readonly Plugin plugin;
    public string[] NativeBindings { get; }
    public string Manifest { get; }
    public string Root { get; }
    public string Name { get; }
    public string ModuleName { get; }
    public string ScenePath { get; }
    public Document Scene { get; }
    public IGameModule Module { get; }
    public static GameProject Open(string manifest) => new(Path.GetFullPath(Directory.Exists(manifest) ? Path.Combine(manifest, "Game.maxy") : manifest));
    GameProject(string manifest)
    {
        Manifest = manifest;
        Root = Path.GetDirectoryName(manifest)!;
        var data = JsonSerializer.Deserialize<Metadata>(File.ReadAllText(manifest), Document.Json);
        if (data == null || string.IsNullOrWhiteSpace(data.Name) || string.IsNullOrWhiteSpace(data.Module) ||
           !data.Module.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '-') ||
           string.IsNullOrWhiteSpace(data.Scene) || Path.GetFileName(data.Scene) != data.Scene || !data.Scene.EndsWith(".scene", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("无效的项目清单");
        Name = data.Name;
        ModuleName = data.Module;
        ScenePath = Path.Combine(Root, data.Scene);
        Scene = Document.Load(ScenePath);
        string folder = Path.Combine(Root, "Bin");
        var dll = Path.Combine(folder, ModuleName + ".dll");
        if (!File.Exists(dll)) throw new FileNotFoundException("请先将项目模块发布到 Bin 目录", dll);
        NativeBindings = data.NativeBindings ?? [];
        plugin = new Plugin(folder, NativeBindings);
        try
        {
            var type = plugin.LoadFromAssemblyPath(dll).GetExportedTypes().Single(t => !t.IsAbstract && typeof(IGameModule).IsAssignableFrom(t));
            Module = (IGameModule)Activator.CreateInstance(type)!;
            Module.Validate(Scene);
        }
        catch { Dispose(); throw; }
    }
    bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Module?.Dispose(); } finally { plugin.Unload(); }
    }
}
