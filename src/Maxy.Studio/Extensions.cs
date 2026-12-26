using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Maxy.Runtime;
using API = Maxy.Editor;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed class ExtensionSet : IDisposable
    {
        public ExtensionCompiler? Compiler;
        public readonly Dictionary<string, API.Editor> Inspectors = [];
        public readonly Dictionary<(string, string), API.PropertyDrawer> Drawers = [];
        public readonly SortedDictionary<string, Action<API.EditorContext>> Commands = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Action<API.EditorContext>> Buttons = [];
        public readonly Dictionary<Type, (Window Window, Action Refresh)> Windows = [];
        public void Dispose()
        {
            foreach (var entry in Windows.Values.ToArray()) entry.Window.Close();
            Windows.Clear();
            Compiler?.Dispose();
        }

        public void Discover(IGameModule module)
        {
            if (Compiler?.Assembly == null) return;
            var catalog = Playback.Catalog(module);
            string Key(Type target)
            {
                if (target.Assembly != module.GetType().Assembly || !typeof(Behaviour).IsAssignableFrom(target) ||
                    !catalog.ContainsKey(target.Name)) throw new InvalidOperationException($"找不到组件 {target.FullName}");
                return target.Name;
            }
            foreach (var type in Compiler.Assembly.GetExportedTypes())
            {
                if (type.GetCustomAttribute<API.CustomEditorAttribute>() is { } editor)
                    Inspectors.Add(Key(editor.Target), (API.Editor)Activator.CreateInstance(type)!);
                foreach (var drawer in type.GetCustomAttributes<API.CustomPropertyDrawerAttribute>())
                {
                    var key = Key(drawer.Target);
                    if (!catalog[key].ContainsKey(drawer.Field) && !Playback.TypedFields(module, key).ContainsKey(drawer.Field))
                        throw new InvalidOperationException($"未找到属性 {key}.{drawer.Field}");
                    Drawers.Add((key, drawer.Field), (API.PropertyDrawer)Activator.CreateInstance(type)!);
                }
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    var path = method.GetCustomAttribute<API.MenuItemAttribute>()?.Path;
                    var label = method.GetCustomAttribute<API.ToolbarItemAttribute>()?.Title;
                    if (path == null && label == null) continue;
                    if (method.GetCustomAttribute<System.Runtime.CompilerServices.AsyncStateMachineAttribute>() != null)
                        throw new InvalidOperationException("请使用同步编辑器命令");
                    var run = method.CreateDelegate<Action<API.EditorContext>>();
                    if (path != null)
                    {
                        var parts = path.Split('/');
                        if (parts.Length < 2 || parts.Length > 6 || parts.Any(string.IsNullOrWhiteSpace))
                            throw new InvalidOperationException($"菜单路径无效 {path}");
                        Commands.Add(path, run);
                    }
                    if (label != null) Buttons.Add(label, run);
                }
            }
        }
    }

    ExtensionSet extensions = new();
    readonly StackPanel extensionBar = Row(3);
    FileSystemWatcher? extensionWatcher;
    CancellationTokenSource? extensionLoad;
    bool extensionsEnabled = true;
    Task extensionTask = Task.CompletedTask;
    bool extensionError;

    void WatchExtensions()
    {
        var dir = Path.Combine(project.Root, "Editor");
        if (!Directory.Exists(dir) || extensionWatcher != null) return;
        extensionWatcher = new(dir, "*.cs") { IncludeSubdirectories = true };
        void Changed(object? sender, FileSystemEventArgs e)
        {
            if (IsSource(e.Name) || e is RenamedEventArgs renamed && IsSource(renamed.OldName))
                Dispatcher.UIThread.Post(() => ReloadExtensions(true));
        }
        extensionWatcher.Created += Changed;
        extensionWatcher.Deleted += Changed;
        extensionWatcher.Changed += Changed;
        extensionWatcher.Renamed += Changed;
        extensionWatcher.EnableRaisingEvents = true;
    }

    void StopExtensions()
    {
        extensionWatcher?.Dispose();
        extensionWatcher = null;
        extensionLoad?.Cancel();
        extensionLoad?.Dispose();
        extensionLoad = null;
        var previous = extensions;
        extensions = new();
        previous.Dispose();
    }

    void ReloadExtensions(bool debounceLoad = false)
    {
        if (scriptLifetime.IsCancellationRequested || !extensionsEnabled) return;
        try { WatchExtensions(); }
        catch (Exception ex) { ExtensionFailure(ex); }
        extensionLoad?.Cancel();
        extensionLoad?.Dispose();
        extensionLoad = CancellationTokenSource.CreateLinkedTokenSource(scriptLifetime.Token);
        extensionTask = InstallExtensions(project, debounceLoad, extensionLoad.Token);
    }

    async Task InstallExtensions(GameProject owner, bool delay, CancellationToken token)
    {
        ExtensionSet? next = new();
        try
        {
            if (delay) await Task.Delay(180, token);
            next.Compiler = await ExtensionCompiler.LoadAsync(owner.Root, owner.Module.GetType().Assembly, token);
            if (token.IsCancellationRequested || owner != project) return;
            CommitInspectorEdit();
            next.Discover(owner.Module);
            if (next.Compiler.Issues.Length > 0) PublishDiagnostics(new ScriptBuild(true, false, "") { Issues = next.Compiler.Issues });
            extensionError = false;
            var old = extensions;
            extensions = next;
            next = null;
            old.Dispose();
            UpdateExtensions();
            if (delay) Log("编辑器扩展已更新");
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            extensionError = true;
            if (e is ExtensionCompileException compile)
                PublishDiagnostics(new ScriptBuild(false, false, compile.Message) { Issues = compile.Issues });
            else ExtensionFailure(e);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        finally { next?.Dispose(); }
    }

    void ExtensionFailure(Exception e) => Log("编辑器扩展   " + e.GetBaseException().Message, LogLevel.Error, e.ToString());

    void InvokeExtension(Action action)
    {
        try { action(); }
        catch (Exception e) { ExtensionFailure(e); }
    }

    void UpdateExtensions()
    {
        menuHost.Child = MainMenu();
        extensionBar.Children.Clear();
        foreach (var (label, action) in extensions.Buttons.Take(3))
        {
            var button = Btn(label, () => InvokeExtension(() => action(new ExtensionContext(this))));
            button.FontSize = 11;
            button.Padding = new Thickness(8, 0);
            button.Height = 20;
            button.MaxWidth = 108;
            button.Margin = new Thickness(0, 0, 4, 0);
            extensionBar.Children.Add(button);
        }
        Inspect();
    }

    void AddExtensionMenu(Menu menu)
    {
        if (!HasCodeProject && !Directory.Exists(Path.Combine(project.Root, "Editor"))) return;
        void Register(string path, Action action)
        {
            ItemsControl parent = menu;
            var parts = path.Split('/');
            foreach (string name in parts[..^1])
            {
                var existing = parent.Items.OfType<MenuItem>().FirstOrDefault(item => Equals(item.Header, name));
                if (existing == null)
                {
                    existing = new MenuItem { Header = name, FontSize = 12 };
                    if (parent == menu) existing.Padding = new Thickness(8, 1);
                    parent.Items.Add(existing);
                }
                parent = existing;
            }
            var command = new MenuItem { Header = parts[^1] };
            command.Click += (_, _) => InvokeExtension(action);
            parent.Items.Add(command);
        }
        foreach (var (path, action) in extensions.Commands)
            Register(path, () => action(new ExtensionContext(this)));
        foreach (var (label, action) in extensions.Buttons.Skip(3))
            Register("扩展/工具栏/" + label, () => action(new ExtensionContext(this)));
        Register("扩展/重新编译扩展", () => { extensionsEnabled = true; ReloadExtensions(); });
        if (File.Exists(Path.Combine(project.Root, "Editor", "Editor.csproj")))
            Register("扩展/在 Rider 中编辑扩展", () => OpenSource(Path.Combine(project.Root, "Editor", "Editor.csproj")));
        Register(extensionsEnabled ? "扩展/停用本项目扩展" : "扩展/启用本项目扩展", () =>
        {
            extensionsEnabled = !extensionsEnabled;
            StopExtensions();
            UpdateExtensions();
            if (extensionsEnabled) ReloadExtensions();
        });
    }
}
