using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Program
{
    static string RecentFile => Path.Combine(Root, ".maxy", "recent.txt");

    public static string[] Recent()
    {
        try
        {
            return File.ReadLines(RecentFile).Where(p => Path.IsPathFullyQualified(p) &&
                p.EndsWith(".maxy", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static void Remember(string manifest, bool remove = false)
    {
        if (Args.Contains("--verify") || Args.Contains("--verify-welcome")) return;
        var entries = Recent().Where(p => !p.Equals(manifest, StringComparison.OrdinalIgnoreCase));
        if (!remove) entries = entries.Prepend(manifest);
        var temp = RecentFile + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RecentFile)!);
            try
            {
                File.WriteAllLines(temp, entries.Take(20));
                File.Move(temp, RecentFile, true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (!remove && (e is IOException or UnauthorizedAccessException))
        {
            Trace.TraceWarning(e.Message);
        }
    }
}

sealed partial class Studio
{
    async void ShowWelcome()
    {
        if (await new Welcome().ShowDialog<string?>(this) is string manifest) Switch(manifest);
    }

    static async Task<string?> CreateFromTemplate(Window owner, string path, bool verify = false)
    {
        var dialog = new Window
        {
            Title = "新建项目", FontFamily = owner.FontFamily, Width = 892, Height = 640,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ink("292A2E")
        };
        var shell = new Grid { RowDefinitions = new("64,*,60") };
        dialog.Content = shell;
        var heading = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(Label(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), White, 17, true));
        heading.Children.Add(Label(path, Gray, 12));
        foreach (var label in heading.Children.Cast<TextBlock>()) label.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(heading, path);
        Put(shell, Box(Columns("44,*", VectorIcon(CodeIcon, Mint, 22), heading), "343539", 12), 0);
        var list = new StackPanel { Spacing = 3 };
        var content = new StackPanel { Spacing = 9, Margin = new(22,15) };
        Put(shell, Columns("264,*", Box(new ScrollViewer { Content = list }, "222327", 12), new ScrollViewer { Content = content }), 0, 1);
        var choices = new Dictionary<string, Button>();
        var current = ProjectTemplate.All[0];
        var previews = new Dictionary<string, Bitmap>();
        dialog.Closed += (_, _) => { foreach (var bmp in previews.Values) bmp.Dispose(); };
        void Select(ProjectTemplate t)
        {
            current = t;
            foreach (var (id, button) in choices)
                button.Background = id == t.Id ? Ink(Blue) : Brushes.Transparent;
            content.Children.Clear();
            content.Children.Add(Columns("*,Auto", Label(t.Name, White, 19, true),
                Label($"{t.Dimension}   /   {t.Category}", Mint, 12)));
            if (!previews.TryGetValue(t.Id, out var preview))
            {
                using var stream = typeof(Studio).Assembly.GetManifestResourceStream("Maxy.Preview." + t.Id);
                if (stream != null) previews[t.Id] = preview = new Bitmap(stream);
            }
            if (preview != null)
                content.Children.Add(new Image { Source = preview, Stretch = Stretch.UniformToFill, Height = 161, ClipToBounds = true });
            var intro = Label(t.Description, "CBCCD2", 13);
            intro.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(intro);
            var plan = t.Preview;
            var extras = Catalogue.Where(p => p.Group != "基础" && Included(p, plan)).ToArray();
            content.Children.Add(Label($"功能包    ·    {extras.Length + 4} 项", Gray, 12, true));
            var packs = new StackPanel { Spacing = 6 };
            packs.Children.Add(Columns("30,*", VectorIcon(PackageLock, Gray, 14),
                Label("核心与组件、场景运行时、Vulkan 渲染、桌面播放器", "C3C6CD", 12)));
            foreach (var p in extras)
            {
                var line = Columns("30,*", VectorIcon(p.Icon, p.Color, 15), Label(p.Title, White, 13));
                Help(line, p.Title, p.Description);
                packs.Children.Add(line);
            }
            content.Children.Add(Box(packs, "222327", 12, 4));
            content.Children.Add(Label("起始资产", Gray, 12, true));
            content.Children.Add(Columns("30,*", VectorIcon(Cube, Mint, 15), Label("Main.scene    ·    " + t.SceneContent, White, 13)));
            content.Children.Add(Columns("30,*", VectorIcon(CodeIcon, Mint, 15), Label(t.Dimension == "2D" ? "GameModule.cs    ·    角色移动、灌木碰撞与拾取计数" : t.Id == "ray-tracing" ? "GameModule.cs    ·    环绕镜头与材质参数" : "C# 示例脚本    ·    Orbit、Sway 和配套编辑器工具", White, 13)));
        }

        foreach (var group in ProjectTemplate.All.GroupBy(t => t.Dimension).OrderBy(g => g.Key))
        {
            list.Children.Add(Box(Label(group.Key + "    ·    " + group.Count() + " 个模板", Gray, 12, true), "222327", 7));
            foreach (var t in group)
            {
                var icon = t.Id switch
                {
                    "collect" => "M10 1L13 7L19 8L14 13L15 19L10 16L5 19L6 13L1 8L7 7Z",
                    "first-person" => "M1 10H6 M14 10H19 M10 1V6 M10 14V19 M10 4A6 6 0 1 1 9.99 4",
                    "third-person" => "M10 1A4 4 0 1 1 9.99 1 M3 19V16Q3 11 10 11Q17 11 17 16V19Z",
                    "top-down" => "M1 1H19V19H1Z M10 5L15 15L10 13L5 15Z",
                    "ray-tracing" => Catalogue.Single(p => p.Id == "ray").Icon,
                    "multiplayer" => PlayersIcon, _ => Cube
                };
                var b = Btn("", () => Select(t));
                var color = t.Category switch { "玩法" => Mint, "渲染" => "F1C378", "联机" => "8ABDFD", _ => White };
                b.Content = Columns("34,*,Auto", VectorIcon(icon, color, 18), Label(t.Name, White, 14, true),
                    Label(t.Category, "C5CDD9", 11));
                b.HorizontalAlignment = b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Height = 48;
                b.Focusable = true;
                Avalonia.Automation.AutomationProperties.SetName(b, t.Name);
                Help(b, t.Name, t.Description);
                choices.Add(t.Id, b);
                list.Children.Add(b);
            }
        }
        Select(current);
        var cancel = Btn("取消", () => dialog.Close());
        var accept = Btn("创建项目", () => dialog.Close(current.Id), true);
        accept.IsDefault = true;
        var buttons = Row();
        foreach (var button in new[] { cancel, accept })
        {
            button.Focusable = true;
            button.Width = 92;
            button.Height = 32;
            buttons.Children.Add(button);
        }
        Put(shell, Box(Columns("*,Auto", Label("创建后，可在「窗口 → 包管理器」调整功能包。", Gray, 12), buttons), "343539", 16), 0, 2);
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        if (verify) dialog.Opened += async (_, _) =>
        {
            if (current.Id != "empty") throw new Exception("Unexpected default template");
            foreach (var id in ProjectTemplate.All.OrderBy(t => t.Id == "ray-tracing").Select(t => t.Id))
            {
                choices[id].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(180);
                if (current.Id != id || !HasHelp(choices[id])) throw new Exception("Template selection failed");
                CheckAlignment(dialog, id);
                using var capture = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height));
                capture.Render(dialog);
                capture.Save(Path.Combine(Program.Root, "Verification", $"template-{id}.png"), new PngBitmapEncoderOptions());
            }
            accept.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
        if (await dialog.ShowDialog<string?>(owner) is not string templateId) return null;
        return ProjectFiles.Create(Program.Root, path, templateId);
    }

    internal sealed class Welcome : Window
    {
        const string Surface = "292A2E", Rail = "202125", Accent = "486DA7";
        readonly TextBlock notice = Label("新建项目可在 Rider 中编写 C#。内置示例用于试玩。请只打开可信项目，项目代码会自动执行。", "ADAFB9", 12);
        readonly TextBlock heading = Label("项目", "FFFFFF", 23, true);
        readonly TextBox filter = new() { PlaceholderText = "按名称或路径搜索", FontSize = 13, Height = 35, Background = Ink(Rail), CornerRadius = new(4) };
        readonly StackPanel rows = new() { Spacing = 6 };
        readonly List<Button> sections = [];
        readonly string[] titles = ["全部项目", "最近打开", "内置示例"];
        readonly string[] examples = Program.Projects().ToArray();
        int section;

        public Welcome()
        {
            Title = "Maxy   ·   项目管理";
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            Width = 958; Height = 540; MinWidth = 795; MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ink(Surface);
            var menu = new StackPanel { Spacing = 4 };
            var brand = Row(10);
            brand.Margin = new(12, 4, 0, 29);
            brand.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M0 24 L6 1 L14 13 L23 1 L29 24 H22 L20 14 L14 23 L8 14 L6 24 Z"),
                Fill = Ink("91A4FF"), Width = 29, Height = 24, Stretch = Stretch.Uniform
            });
            brand.Children.Add(Label("Maxy", "F0F0FA", 22, true));
            menu.Children.Add(brand);
            string[] icons = ["M1 1H8V8H1Z M12 1H19V8H12Z M1 12H8V19H1Z M12 12H19V19H12Z",
                "M10 1 A9 9 0 1 1 9.99 1 M10 4V10L15 13", Cube];
            for (int i = 0; i < titles.Length; i++)
            {
                int page = i;
                var nav = ActionButton(titles[i], icons[i], () => SelectPage(page));
                nav.HorizontalAlignment = HorizontalAlignment.Stretch;
                nav.HorizontalContentAlignment = HorizontalAlignment.Left;
                nav.Height = 40;
                sections.Add(nav);
                menu.Children.Add(nav);
            }
            var version = typeof(Program).Assembly.GetName().Version!.ToString(3);
            var foot = Label($"Maxy Engine   {version}", "9C9FA9", 12);
            foot.Margin = new(13, 0);
            var side = new Grid { RowDefinitions = new("*,Auto"), Margin = new(14, 23) };
            Put(side, menu, 0);
            Put(side, foot, 0, 1);
            var open = ActionButton("打开项目", "M1 17V3H8L10 6H18V9 M1 17L4 9H21L18 17Z", Browse);
            var create = ActionButton("新建项目", "M1 9H17 M9 1V17", Create);
            Help(create, "新建项目", "选择空文件夹，然后选择轻量或实时 GI 光照预设。创建后可在项目设置中切换。");
            create.Background = Ink(Accent);
            create.Margin = new(10, 0, 0, 0);
            var top = Columns("*,Auto,Auto", heading, open, create);
            var main = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), Margin = new(28, 25, 28, 20) };
            Put(main, top, 0);
            filter.Margin = new(0, 20, 0, 18);
            Put(main, filter, 0, 1);
            Put(main, new ScrollViewer { Content = rows }, 0, 2);
            notice.TextWrapping = TextWrapping.Wrap;
            notice.MaxHeight = 55;
            notice.Margin = new(0, 14, 0, 0);
            Put(main, notice, 0, 3);
            Content = Columns("186,*", Box(side, Rail, 0), main);
            SelectPage(0);
            filter.TextChanged += (_, _) => Refresh();
            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && Owner != null) Close();
                if (e.KeyModifiers != KeyModifiers.Control) return;
                if (e.Key == Key.F) { filter.Focus(); filter.SelectAll(); }
                else if (e.Key == Key.N) Create();
                else if (e.Key == Key.O) Browse();
                else return;
                e.Handled = true;
            };
            if (Program.Args.Contains("--verify-welcome")) Opened += async (_, _) =>
            {
                await Task.Delay(300);
                using var capture = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
                CheckAlignment(this, "welcome");
                capture.Render(this);
                string dir = Directory.CreateDirectory(Path.Combine(Program.Root, "Verification")).FullName;
                capture.Save(Path.Combine(dir, "welcome.png"), new PngBitmapEncoderOptions());
                string target = Path.Combine(dir, Guid.NewGuid().ToString("N"), "RayGallery");
                if (await CreateFromTemplate(this, target, true) == null || BuildSettings.Load(target).Lighting is not { RealtimeGI: true, RayTracedShadows: true, HardwareRayTracing: true })
                    throw new Exception("New project did not save the selected GI preset");
                Close();
            };
        }

        static Button ActionButton(string title, string icon, Action run)
        {
            var button = Btn("", run);
            var line = Row(10);
            line.Children.Add(VectorIcon(icon, "EFEFF3", 15));
            line.Children.Add(Label(title));
            button.Content = line;
            button.Focusable = true;
            button.CornerRadius = new(4);
            button.Background = Ink("414349");
            button.Padding = new(14, 5);
            button.Height = 35;
            return button;
        }

        void SelectPage(int index)
        {
            section = index;
            heading.Text = titles[index];
            for (int i = 0; i < sections.Count; i++)
                sections[i].Background = i == index ? Ink("344766") : Brushes.Transparent;
            filter.Text = "";
            Refresh();
        }

        void Refresh()
        {
            rows.Children.Clear();
            var recent = Program.Recent();
            var paths = section switch
            {
                1 => recent,
                2 => examples,
                _ => recent.Union(examples, StringComparer.OrdinalIgnoreCase)
            };
            foreach (var manifest in paths)
            {
                bool sample = examples.Contains(manifest, StringComparer.OrdinalIgnoreCase);
                var folder = Path.GetDirectoryName(manifest)!;
                var name = Path.GetFileName(folder);
                var (title, hint, color) = (sample ? name : "") switch
                {
                    "Sandbox" => ("Sandbox", "3D 展厅", "46587F"),
                    "CubeRun" => ("Cube Run", "闯关游戏", "795048"),
                    "PhysicsPlayground" => ("Physics Playground", "物理实验", "31615D"),
                    _ => (name, sample ? "内置示例" : File.Exists(Path.Combine(folder, "Code", "Game.csproj")) ? "C#   /   Rider" : "本地项目", "474869")
                };
                if (!(manifest + title + hint).Contains(filter.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                bool available = File.Exists(manifest);
                var item = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new(14, 0) };
                var label = Label(title, "F2F2F6", 15, true);
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                item.Children.Add(label);
                var path = Label(sample ? Path.GetRelativePath(Program.Root, folder) : folder, "B8BAC5", 12);
                path.TextTrimming = TextTrimming.CharacterEllipsis;
                item.Children.Add(path);
                var symbol = sample ? name switch { "Sandbox" => PictureIcon, "CubeRun" => GemIcon, "PhysicsPlayground" => StackIcon, _ => Cube } : File.Exists(Path.Combine(folder, "Code", "Game.csproj")) ? CodeIcon : Cube;
                var mark = Box(VectorIcon(symbol, "FFFFFF", 23), color, 11, 6);
                mark.VerticalAlignment = VerticalAlignment.Center;
                var kind = available ? Label(hint, "C5C9D6", 12) : Label("路径失效", "F0B67B", 12);
                var body = Columns("Auto,*,90", mark, item, kind);
                var launch = Btn("", () => OpenProject(manifest));
                launch.Focusable = true;
                launch.HorizontalAlignment = launch.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                launch.Background = Brushes.Transparent;
                launch.Padding = new(16, 15, 0, 15);
                launch.Content = body;
                launch.IsEnabled = available;
                ToolTip.SetTip(launch, manifest);
                var more = Btn("•••", () => { });
                more.Focusable = true;
                more.Background = Brushes.Transparent;
                more.Margin = new(0, 0, 12, 0);
                more.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(more, "项目操作");
                more.Click += (_, _) =>
                {
                    var menu = new ContextMenu();
                    void AddItem(string text, Action action)
                    {
                        var command = new MenuItem { Header = text };
                        command.Click += (_, _) =>
                        {
                            try { action(); } catch (Exception error) { Error(error); }
                        };
                        menu.Items.Add(command);
                    }
                    if (available)
                    {
                        AddItem("打开项目", () => OpenProject(manifest));
                        AddItem("在资源管理器中显示", () => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder } }));
                    }
                    if (recent.Contains(manifest, StringComparer.OrdinalIgnoreCase))
                        AddItem("从最近记录移除", () => { Program.Remember(manifest, true); Refresh(); });
                    if (menu.Items.Count != 0) menu.Open(more);
                };
                rows.Children.Add(Box(Columns("*,Auto", launch, more), "35363C", 0, 5));
            }
            if (rows.Children.Count == 0)
                rows.Children.Add(Label(!string.IsNullOrWhiteSpace(filter.Text) ? "没有找到匹配的项目。" :
                    section == 1 ? "暂无记录。打开一个项目后，它会出现在这里。" :
                    section == 2 ? "未安装示例项目。" : "选择「新建项目」开始，或打开已有项目。", Gray));
        }

        void Error(Exception error)
        {
            notice.Foreground = Ink("F5BA8B");
            notice.Text = error.GetBaseException().Message;
            ToolTip.SetTip(notice, notice.Text);
        }

        void OpenProject(string manifest)
        {
            if (Owner != null) { Close(manifest); return; }
            try
            {
                var project = GameProject.Open(manifest);
                Studio editor;
                try { editor = new Studio(project); editor.Show(); }
                catch { project.Dispose(); throw; }
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
                    life.MainWindow = editor;
                Program.Remember(project.Manifest);
                Close();
            }
            catch (Exception e) { Error(e); }
        }

        async void Browse()
        {
            try
            {
                var items = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "选择受信任的项目文件",
                    FileTypeFilter = [new FilePickerFileType("Maxy") { Patterns = ["*.maxy"] }]
                });
                if (items.FirstOrDefault()?.TryGetLocalPath() is string path) OpenProject(path);
            }
            catch (Exception e) { Error(e); }
        }

        async void Create()
        {
            try
            {
                var items = await StorageProvider.OpenFolderPickerAsync(new() { Title = "选择或新建一个空文件夹，文件夹名称将作为项目名称" });
                if (items.FirstOrDefault()?.TryGetLocalPath() is string path &&
                    await CreateFromTemplate(this, path) is string manifest) OpenProject(manifest);
            }
            catch (Exception e) { Error(e); }
        }
    }
}
