using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Win32;

namespace Maxy.Studio;

sealed partial class Studio
{
    string RiderProject => Path.Combine(project.Root, "Code", "Game.csproj");
    bool HasCodeProject => File.Exists(RiderProject);

    internal static string? FindRider()
    {
        var configured = Environment.GetEnvironmentVariable("MAXY_RIDER")?.Trim('"');
        if (configured != null && Path.IsPathFullyQualified(configured) && File.Exists(configured)) return configured;

        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string dir = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(dir)) continue;
            foreach (var exe in new[] { "rider64.exe", "rider.exe" })
            {
                string path = Path.Combine(dir, exe);
                if (File.Exists(path)) return path;
            }
        }
        if (!OperatingSystem.IsWindows()) return null;

        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var apps = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (apps == null) continue;
            foreach (var name in apps.GetSubKeyNames().Where(n => n.StartsWith("JetBrains Rider ", StringComparison.OrdinalIgnoreCase)).OrderDescending())
            {
                using var install = apps.OpenSubKey(name);
                if (install?.GetValue("InstallLocation") is not string root) continue;
                string path = Path.Combine(root, "bin", "rider64.exe");
                if (File.Exists(path)) return path;
            }
        }
        return null;
    }

    void OpenRider() => LaunchRider(null, 1, 0);
    void OpenSource(string path, int line = 1) => LaunchRider(path, line, 0);
    void OpenDiagnostic(string file, int line, int column) => LaunchRider(file, line, column);

    void LaunchRider(string? source, int line, int column)
    {
        if (!HasCodeProject) { Log("该项目未附 Code/Game.csproj，请新建一个空白项目来编写脚本。", LogLevel.Warning); return; }
        try
        {
            var exe = preferences.RiderPath.Length == 0 ? FindRider() : preferences.RiderPath;
            if (exe == null) { Log("未找到 Rider。请设置 MAXY_RIDER 为 rider64.exe 的完整路径，或手动打开 " + RiderProject, LogLevel.Warning); return; }
            var editorProject = Path.Combine(project.Root, "Editor", "Editor.csproj");
            var solution = source == editorProject ? editorProject : RiderProject;
            if (solution == source) source = null;
            var code = Path.GetDirectoryName(solution)!;
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = code, ArgumentList = { solution } };
            if (source != null)
            {
                var file = Path.GetFullPath(source, code);
                if (!File.Exists(file) && !Path.IsPathRooted(source)) file = Path.GetFullPath(source, project.Root);
                if (!File.Exists(file)) { Log("找不到源码文件 " + file, LogLevel.Warning); return; }
                start.ArgumentList.Add("--line");
                start.ArgumentList.Add(Math.Max(1, line).ToString(CultureInfo.InvariantCulture));
                if (column > 0)
                {
                    start.ArgumentList.Add("--column");
                    start.ArgumentList.Add(column.ToString(CultureInfo.InvariantCulture));
                }
                start.ArgumentList.Add(file);
            }
            using var process = Process.Start(start);
            Log("已请求 Rider 打开 " + (source ?? RiderProject));
        }
        catch (Exception ex) { Log("打开 Rider 失败   " + ex.Message, LogLevel.Error, ex.ToString()); }
    }

    internal static string WriteBehaviour(string directory, string name)
    {
        if (!SyntaxFacts.IsValidIdentifier(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ||
            name is "Update" or "Start" or "Speed" or "Transform" or "time" or "origin" or "Behaviour" ||
            name.Any(c => c != '_' && !char.IsLetterOrDigit(c)))
            throw new ArgumentException("请使用有效的 C# 类名，例如 MovingPlatform。");
        string upper = name.ToUpperInvariant();
        if (upper is "CON" or "NUL" or "AUX" or "PRN" ||
            (upper.Length == 4 && upper[..3] is "COM" or "LPT" && "0123456789".Contains(upper[3])))
            throw new ArgumentException("Windows 保留文件名，请换一个名称。");
        var path = Path.Combine(directory, name + ".cs");
        if (File.Exists(path)) throw new IOException("同名脚本已存在，请换一个名称。");
        // CreateNew also prevents overwriting files created after the check.
        using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None));
        writer.WriteLine($$"""
            using Maxy.Runtime;

            namespace GameScripts;

            // 在检查器中将脚本添加到对象，按 F5 测试上下移动。
            public sealed class {{name}} : Behaviour
            {
                public float Speed { get; set; } = 2f;

                private float origin, time;

                public override void Start() => origin = Transform.Position.Y;

                public override void Update(float deltaSeconds)
                {
                    time += deltaSeconds;
                    Transform.Position = Transform.Position with { Y = origin + 0.5f * global::System.MathF.Sin(time * Speed) };
                }
            }
            """);
        return path;
    }

    async void CreateBehaviour()
    {
        if (!HasCodeProject) { Log("该项目未附源码。请新建一个空白项目来编写脚本。", LogLevel.Warning); return; }
        var dialog = new Window
        {
            Title = "新建 C# 脚本", FontFamily = FontFamily, Icon = Icon,
            Width = 430, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            Background = Ink(PanelColor), WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var body = new StackPanel { Margin = new Thickness(18), Spacing = 12 };
        var field = new TextBox { Text = "MovingPlatform", MaxLength = 100, FontSize = 13, Background = Ink(Inset) };
        var note = Label("脚本保存在 Code 目录。编译后可从检查器添加到对象。", Gray, 12);
        note.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var actions = Row();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        void Create()
        {
            try
            {
                var file = WriteBehaviour(Path.GetDirectoryName(RiderProject)!, field.Text?.Trim() ?? "");
                dialog.Close();
                Log("已创建 " + file);
                OpenSource(file, 8);
            }
            catch (Exception ex) { note.Foreground = Ink("F5C47C"); note.Text = ex.Message; }
        }
        actions.Children.Add(Btn("取消", () => dialog.Close()));
        actions.Children.Add(Btn("创建并用 Rider 打开", Create, true));
        body.Children.Add(Label("组件类名", White, 13, true));
        body.Children.Add(field);
        body.Children.Add(note);
        body.Children.Add(actions);
        dialog.Content = body;
        dialog.Opened += (_, _) => { field.Focus(); field.SelectAll(); };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Create(); }
            if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); }
        };
        await dialog.ShowDialog(this);
    }
}
