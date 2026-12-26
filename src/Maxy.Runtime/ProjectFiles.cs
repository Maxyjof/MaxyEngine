using System.Text.Json;

namespace Maxy.Runtime;

/// <summary>Builds self-contained projects from the files shipped with this editor.</summary>
public static class ProjectFiles
{
    static readonly string[] Notices = ["LICENSE", "THIRD-PARTY.txt", "DotNet-LICENSE.txt", "DotNet-NOTICES.txt"];

    const string host = "Maxy.Player.exe";

    public static BuildSettings ValidateExport(GameProject project, Document scene, string appRoot)
    {
        return Validate(project, scene, appRoot, out _, out _);
    }

    sealed record UiBundle(UiDocument? Main, Dictionary<string, UiDocument> Lazy, UiDocument Assets);

    static UiBundle CollectLayouts(string root)
    {
        var main = UiDocument.LoadProject(root);
        var lazy = new Dictionary<string, UiDocument>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in UiDocument.LayoutFiles(root).Where(UiDocument.IsLazy))
        {
            var doc = UiDocument.Load(root, file) ?? throw new FileNotFoundException($"找不到布局「{file}」。");
            UiLayouts.CheckPermanentIds(main == null ? [] : [main], doc, file);
            if (!lazy.TryAdd(file, doc)) throw new InvalidDataException($"按需布局文件名冲突「{file}」。");
        }
        // Collect image references only. Independent layouts keep their own styles and binding IDs.
        var documents = main == null ? lazy.Values.AsEnumerable() : lazy.Values.Prepend(main);
        var assets = new UiDocument
        {
            Panels = [.. documents.SelectMany(d => d.Panels)],
            Templates = [.. documents.SelectMany(d => d.Templates)]
        };
        UiImages.ValidateAssets(root, assets);
        return new(main, lazy, assets);
    }

    static BuildSettings Validate(GameProject project, Document scene, string appRoot, out PackagePlan plan, out UiBundle ui)
    {
        var settings = BuildSettings.Load(project.Root);
        settings.EnsureSupported();
        ui = CollectLayouts(project.Root);
        string name = ExecutableName(settings, project);
        BuildSettings.ValidateExecutable(name);
        scene.Validate();
        project.Module.Validate(scene);
        Playback.ValidateComponents(project.Module, scene);
        plan = PackagePlan.Resolve(project, scene, settings.Packages, settings.Lighting);
        foreach (string asset in plan.Assets)
            if (!File.Exists(Path.Combine(appRoot, "Players", "Assets", asset)))
                throw new FileNotFoundException($"缺少功能包资源 {asset}。请重新生成播放器。");
        var player = Path.Combine(appRoot, "Players", plan.Variant);
        if (!File.Exists(Path.Combine(player, host)))
            throw new FileNotFoundException($"缺少运行时 Players/{plan.Variant}。请运行 Develop.ps1 -BuildOnly -WithPlayers 或使用完整发布版。");
        if (!host.Equals(name + ".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(player, name + ".exe")))
            throw new InvalidDataException("可执行文件名与独立运行时文件冲突。");
        foreach (var module in project.NativeBindings.Prepend(project.ModuleName))
        {
            if (!File.Exists(Path.Combine(project.Root, "Bin", module + ".dll")))
                throw new FileNotFoundException($"项目缺少 Bin/{module}.dll，请重新编译项目。");
        }
        return settings;
    }

    static string ExecutableName(BuildSettings settings, GameProject project) =>
        settings.ExecutableName.Length == 0 ? project.ModuleName : settings.ExecutableName;

    public static string Export(GameProject project, Document scene, string appRoot)
    {
        var settings = Validate(project, scene, appRoot, out var plan, out var ui);
        var player = Path.Combine(appRoot, "Players", plan.Variant);
        var tag = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff", System.Globalization.CultureInfo.InvariantCulture);
        var folder = Path.GetFullPath(Path.Combine(appRoot, "Builds", project.ModuleName + "-" + tag));
        var exe = Path.Combine(folder, ExecutableName(settings, project) + ".exe");
        Directory.CreateDirectory(folder);

        foreach (var file in Notices)
        {
            string source = Path.Combine(appRoot, file);
            if (File.Exists(source)) File.Copy(source, Path.Combine(folder, file), true);
        }
        var modules = PackagePlan.Modules(project, out _);
        WriteProject(folder, project.Root, project.Name, project.ModuleName, scene, project.NativeBindings, modules);
        foreach (var asset in plan.Assets)
        {
            string destination = Path.Combine(folder, asset);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(appRoot, "Players", "Assets", asset), destination);
        }
        if (plan.Prefabs)
        {
            foreach (var prefab in PackagePlan.PrefabFiles(project.Root))
            {
                var dir = Directory.CreateDirectory(Path.Combine(folder, "NetworkPrefabs"));
                File.Copy(prefab, Path.Combine(dir.FullName, Path.GetFileName(prefab)));
            }
        }
        if (plan.Maps)
        {
            foreach (var map in PackagePlan.ExtraMaps(project))
                File.Copy(map, Path.Combine(folder, Path.GetFileName(map)));
        }
        File.WriteAllLines(Path.Combine(folder, "Packages.txt"),
            [$"Player={plan.Variant}", $"Network={plan.Network}", $"WebDebug={plan.WebDebug}", plan.Reason, ..plan.Assets,
             ..(ui.Main == null ? Array.Empty<string>() : [UiDocument.FileName]),
             ..ui.Lazy.Keys.Select(file => "UI/" + file),
             ..UiImages.Assets(ui.Assets).Select(a => a.Path),
             ..modules.Select(m => $"Bin/{m}.dll")]);
        ui.Main?.Save(folder);
        foreach (var (file, doc) in ui.Lazy) doc.Save(folder, file);
        UiImages.CopyAssets(project.Root, folder, ui.Assets);
        settings.Save(folder);
        // Leave no launchable executable in an incomplete export.
        File.Copy(Path.Combine(player, host), exe);
        return exe;
    }

    public static string Create(string appRoot, string emptyFolder, string templateId = "empty")
    {
        var folder = new DirectoryInfo(emptyFolder);
        if (folder.Exists && folder.EnumerateFileSystemInfos().Any())
            throw new IOException("请为新工程选择一个空目录。");
        var preset = ProjectTemplate.Find(templateId);
        var template = Path.GetFullPath(Path.Combine(appRoot, "Templates", preset.Dimension == "2D" ? "Island" : "Sandbox"));
        if (!File.Exists(Path.Combine(template, "Game.maxy")))
            throw new FileNotFoundException("缺少项目模板，请重新生成模板资源。");
        var scene = Document.Load(Path.Combine(template, preset.SourceScene));
        if (!preset.Preview.Network)
            scene = new Document(scene.Items.Select(n => n with { Network = null }).ToArray());
        if (preset.ViewMode != 0)
            scene.Items.First(n => n.Kind == "Visitor").Parameters["ViewMode"] = preset.ViewMode;
        var code = Path.Combine(template, "Code");
        if (Path.GetRelativePath(template, folder.FullName).Split(Path.DirectorySeparatorChar)[0] != ".."
            && !Path.IsPathRooted(Path.GetRelativePath(template, folder.FullName)))
            throw new IOException("新工程不能创建在模板目录内。");
        folder.Create();
        preset.Settings.Save(folder.FullName);
        if (Directory.Exists(code)) CopyTree(code, Path.Combine(folder.FullName, "Code"));
        var editor = Path.Combine(template, "Editor");
        if (Directory.Exists(editor)) CopyTree(editor, Path.Combine(folder.FullName, "Editor"));
        return WriteProject(folder.FullName, template, folder.Name, "Sandbox", scene);
    }

    static string WriteProject(string folder, string source, string name, string module, Document scene, string[]? bindings = null, IReadOnlyCollection<string>? modules = null)
    {
        var input = Path.Combine(source, "Bin");
        if (!File.Exists(Path.Combine(input, module + ".dll")))
            throw new FileNotFoundException($"项目缺少 Bin/{module}.dll");
        var output = Directory.CreateDirectory(Path.Combine(folder, "Bin"));
        foreach (string item in modules ?? [module])
            File.Copy(Path.Combine(input, item + ".dll"), Path.Combine(output.FullName, item + ".dll"));
        scene.Save(Path.Combine(folder, "Main.scene"));
        var manifest = Path.Combine(folder, "Game.maxy");
        File.WriteAllText(manifest, JsonSerializer.Serialize(
            new GameProject.Metadata(name, module, "Main.scene", bindings), ProjectJson.Default.Metadata));
        return manifest;
    }

    static void CopyTree(string source, string destination, string? skip = null)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        };
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", options))
        {
            var relative = Path.GetRelativePath(source, file);
            if (relative.Equals(skip, StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
