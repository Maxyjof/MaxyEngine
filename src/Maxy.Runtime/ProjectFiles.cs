using System.Text.Json;

namespace Maxy.Runtime;

/// <summary>Builds self-contained projects from the files shipped with this editor.</summary>
public static class ProjectFiles
{
    static readonly string[] Notices = ["LICENSE", "THIRD-PARTY.txt", "DotNet-LICENSE.txt", "DotNet-NOTICES.txt"];

    const string host = "Maxy.Player.exe";

    public static BuildSettings ValidateExport(GameProject project, Document scene, string appRoot)
    {
        var settings = BuildSettings.Load(project.Root);
        settings.EnsureSupported();
        string name = ExecutableName(settings, project);
        BuildSettings.ValidateExecutable(name);
        scene.Validate();
        project.Module.Validate(scene);
        Playback.ValidateComponents(project.Module, scene);
        var player = Path.Combine(appRoot, "Player");
        if (!File.Exists(Path.Combine(player, host)))
            throw new FileNotFoundException("缺少独立运行时。请先执行 Publish.ps1 并使用发布版编辑器。");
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
        var settings = ValidateExport(project, scene, appRoot);
        var player = Path.Combine(appRoot, "Player");
        var tag = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff", System.Globalization.CultureInfo.InvariantCulture);
        var folder = Path.GetFullPath(Path.Combine(appRoot, "Builds", project.ModuleName + "-" + tag));
        var exe = Path.Combine(folder, ExecutableName(settings, project) + ".exe");
        Directory.CreateDirectory(folder);
        CopyTree(player, folder, host);
        foreach (var file in Notices)
        {
            string source = Path.Combine(appRoot, file);
            if (File.Exists(source)) File.Copy(source, Path.Combine(folder, file), true);
        }
        WriteProject(folder, project.Root, project.Name, project.ModuleName, scene, project.NativeBindings);
        settings.Save(folder);
        // Leave no launchable executable in an incomplete export.
        File.Copy(Path.Combine(player, host), exe);
        return exe;
    }

    public static string Create(string appRoot, string emptyFolder, bool? realtimeGI = null)
    {
        var folder = new DirectoryInfo(emptyFolder);
        if (folder.Exists && folder.EnumerateFileSystemInfos().Any())
            throw new IOException("请为新工程选择一个空目录。");
        var template = Path.GetFullPath(Path.Combine(appRoot, "Templates", "Sandbox"));
        if (!File.Exists(Path.Combine(template, "Game.maxy")))
            throw new FileNotFoundException("缺少 Sandbox 模板。请在发布版编辑器中创建工程。");
        var scene = Document.Load(Path.Combine(template, "Main.scene"));
        var code = Path.Combine(template, "Code");
        if (Path.GetRelativePath(template, folder.FullName).Split(Path.DirectorySeparatorChar)[0] != ".."
            && !Path.IsPathRooted(Path.GetRelativePath(template, folder.FullName)))
            throw new IOException("新工程不能创建在模板目录内。");
        var settings = BuildSettings.Load(template);
        if (realtimeGI is bool gi) settings = settings with { Lighting = settings.Lighting with { RealtimeGI = gi } };
        folder.Create();
        settings.Save(folder.FullName);
        if (Directory.Exists(code)) CopyTree(code, Path.Combine(folder.FullName, "Code"));
        var editor = Path.Combine(template, "Editor");
        if (Directory.Exists(editor)) CopyTree(editor, Path.Combine(folder.FullName, "Editor"));
        return WriteProject(folder.FullName, template, folder.Name, "Sandbox", scene);
    }

    static string WriteProject(string folder, string source, string name, string module, Document scene, string[]? bindings = null)
    {
        var input = Path.Combine(source, "Bin");
        if (!File.Exists(Path.Combine(input, module + ".dll")))
            throw new FileNotFoundException($"项目缺少 Bin/{module}.dll");
        var output = Directory.CreateDirectory(Path.Combine(folder, "Bin"));
        foreach (string dll in Directory.EnumerateFiles(input, "*.dll"))
            File.Copy(dll, Path.Combine(output.FullName, Path.GetFileName(dll)));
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
