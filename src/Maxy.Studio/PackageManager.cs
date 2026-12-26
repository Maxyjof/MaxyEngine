using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    const string PackageLock = "M3 8H17V19H3Z M6 8V5 A4 4 0 0 1 14 5V8 M10 12V15";
    const string PackageSearch = "M8 1A7 7 0 1 0 8 15A7 7 0 1 0 8 1 M13 13L19 19";
    const string PackageCheck = "M2 10L7 15L18 4";

    async void OpenPackages()
    {
        try { await ManagePackages(this, BuildSettings.Load(project.Root)); }
        catch (Exception e) { Log(e.GetBaseException().Message, LogLevel.Error); }
    }

    async Task<PackageSettings?> ManagePackages(Window owner, BuildSettings initial, string? verify = null)
    {
        bool standalone = owner == this;
        var window = new Window
        {
            Title = "包管理器  —  " + project.Name, Icon = Icon, FontFamily = FontFamily,
            Background = Ink(Dark), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 1060, Height = 674, MinWidth = 900, MinHeight = 520, ShowInTaskbar = false
        };
        var draft = initial.Packages;
        PackageSettings? result = null;
        var selected = Catalogue.First(x => x.Id == "network");
        var scope = "全部包";
        string tab = "概述";
        string? error = null;
        string? info = null;
        bool installing = false;
        var shell = new Grid { RowDefinitions = new("43,*,45") };
        window.Content = shell;
        var search = new TextBox
        {
            PlaceholderText = "搜索包名、标识或文件", Height = 26, MinHeight = 0, FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
            BorderThickness = default, Padding = new(2,0)
        };
        var clear = Btn("×", () => search.Text = "");
        clear.Padding = default;
        clear.Background = Brushes.Transparent;
        Help(clear, "清空搜索", "恢复当前分类下的所有功能包。");
        var refresh = Btn("重新检测", () => { });
        var top = Columns("180,*,98,300", Caption(Carton, "包管理器", White, 16),
            Label("Windows  /  x64     ·     内置包", Gray, 12), refresh,
            Box(Columns("27,*,26", VectorIcon(PackageSearch, Gray, 13), search, clear), Inset, 0, 3));
        top.Margin = new(15, 7, 12, 7);
        refresh.Margin = new(0, 0, 12, 0);
        Put(shell, Box(top, "363638", 0), 0);
        var nav = new StackPanel();
        var rows = new StackPanel();
        var details = new StackPanel { Margin = new(19,16), Spacing = 12 };
        var listTitle = Label("", White, 12, true);
        var listBox = new Grid { RowDefinitions = new("35,*") };
        Put(listBox, Box(Columns("*,Auto", listTitle, Label("构建状态", Gray, 11)), "373739", 10), 0);
        Put(listBox, new ScrollViewer { Content = rows }, 0, 1);
        var columns = Columns("176,1,0.91*,1,1.2*", Box(new ScrollViewer { Content = nav }, "303033", 0),
            new Border(), Box(listBox, "29292B", 0), new Border(), Box(new ScrollViewer { Content = details }, "343436", 0));
        columns.Margin = new(0,1);
        Put(shell, columns, 0, 1);
        var summary = Label("", Gray, 12);
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        var reset = Btn("还原更改", () => { });
        var cancel = Btn("取消", window.Close);
        var apply = Btn(standalone ? "保存到项目" : "应用到设置", () => { }, true);
        var buttons = Row(7);
        foreach (var button in new[] { reset, cancel, apply }) buttons.Children.Add(button);
        var foot = Columns("*,Auto", summary, buttons);
        foot.Margin = new(14,8);
        Put(shell, Box(foot, "303033", 0), 0, 2);

        static TextBlock Paragraph(string text, string color = Gray)
        {
            var label = Label(text, color, 13);
            label.TextWrapping = TextWrapping.Wrap;
            label.LineHeight = 21;
            return label;
        }

        static Button Entry(Control content, Action action, bool chosen, int height)
        {
            var b = Btn("", action);
            b.Content = content;
            b.Focusable = true;
            b.HorizontalAlignment = b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Height = height;
            b.Padding = new(10,0);
            b.CornerRadius = default;
            b.Background = chosen ? Ink(Blue) : Brushes.Transparent;
            return b;
        }

        void SelectPackage(PackageInfo item)
        {
            selected = item;
            tab = "概述";
            info = null;
            Refresh();
        }

        void Change(string id, bool? next)
        {
            var old = draft;
            draft = Choose(draft, id, next);
            var affected = Catalogue.Where(x => x.Id != id && Choice(old,x.Id) != Choice(draft,x.Id)).Select(x => x.Title);
            info = affected.Any() ? "已联动调整 " + string.Join("、", affected) : null;
            Refresh();
        }

        void Refresh()
        {
            error = null;
            PackagePlan? plan = null;
            try { plan = PackagePlan.Resolve(project, EditableScene, draft, initial.Lighting); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or BadImageFormatException)
            {
                error = ex.Message;
                try { plan = PackagePlan.Resolve(project, EditableScene, draft with { Network = PackageMode.Auto, RealtimeGI = true }, initial.Lighting); }
                catch (Exception) { /* Keep the diagnostic and allow correction. */ }
            }
            bool Active(PackageInfo item) => plan != null ? Included(item, plan) : Choice(draft, item.Id) == true;
            bool Changed(PackageInfo item) => Choice(draft, item.Id) != Choice(initial.Packages, item.Id);
            bool Matches(PackageInfo item, string filter) => filter switch
            {
                "全部包" => true, "已包含" => Active(item), "已排除" => !Active(item),
                "待应用" => Changed(item), _ => item.Group == filter
            };
            var query = search.Text?.Trim() ?? "";
            bool Found(PackageInfo item) => (item.Title + " maxy." + item.Id + " " + string.Join(' ', item.Files))
                .Contains(query, StringComparison.OrdinalIgnoreCase);
            var visible = Catalogue.Where(x => Matches(x,scope) && Found(x)).ToArray();
            if (!visible.Contains(selected) && visible.Length != 0) { selected = visible[0]; tab = "概述"; }
            nav.Children.Clear();
            void Group(string name, params string[] filters)
            {
                var head = Label(name, "A3A6AE", 11, true);
                head.Margin = new(14,18,0,7);
                nav.Children.Add(head);
                foreach (var f in filters)
                {
                    var glyph = f switch { "全部包" => Carton, "已包含" => PackageCheck, "已排除" => "M2 10H18",
                        "待应用" => "M4 3H16V17H4Z M7 7H13 M7 11H12", "基础" => PackageLock, "联机" => PlayersIcon,
                        "调试" => FocusPath, _ => GridPath };
                    var content = Columns("26,*,Auto", VectorIcon(glyph, scope == f ? White : Gray, 14),
                        Label(f == "基础" ? "引擎必需" : f, White, 12), Label(Catalogue.Count(x => Matches(x,f)).ToString(), Gray, 11));
                    nav.Children.Add(Entry(content, () => { scope = f; Refresh(); }, scope == f, 31));
                }
            }
            Group("项目", "全部包", "已包含", "已排除", "待应用");
            Group("分类", "联机", "渲染", "调试", "基础");
            listTitle.Text = $"{(scope == "基础" ? "引擎必需" : scope)}   ({visible.Length})";
            rows.Children.Clear();
            foreach (var item in visible)
            {
                bool active = Active(item);
                var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
                lines.Children.Add(Label(item.Title + (Changed(item) ? "  •" : ""), White, 13, selected == item));
                lines.Children.Add(Label("maxy." + item.Id, selected == item ? "DAE9FF" : "A6AAB2", 11));
                bool locked = item.Group == "基础";
                var state = Label(locked ? "必需" : Choice(draft,item.Id) == null ? (active ? "自动包含" : "自动排除") :
                    active ? "已包含" : "已排除", selected == item ? White : locked ? Gray : active ? "8CD7BD" : "A6AAB2", 11);
                var content = Columns("30,*,Auto,22", VectorIcon(item.Icon, selected == item ? White : item.Color, 17), lines, state,
                    locked ? VectorIcon(PackageLock, Gray, 13) : active ? VectorIcon(PackageCheck, "93E9C4", 13) : VectorIcon("M3 10H17", Gray, 12));
                var row = Entry(content, () => SelectPackage(item), selected == item, 48);
                rows.Children.Add(row);
                if (selected == item)
                    row.Loaded += (_, _) => row.BringIntoView();
            }

            details.Children.Clear();
            if (visible.Length == 0)
            {
                details.Children.Add(Paragraph("没有符合条件的包。请更换分类或清空搜索。"));
                rows.Children.Add(Box(Label("无匹配项", Gray, 12), "29292B"));
            }
            else
            {
                var item = selected;
                bool locked = item.Group == "基础";
                bool active = Active(item);
                var heading = new StackPanel { Spacing = 4 };
                heading.Children.Add(Label(item.Title, White, 19, true));
                heading.Children.Add(Label($"maxy.{item.Id}    ·    Maxy Engine", Gray, 12));
                var marker = Box(Label(locked ? "引擎必需" : active ? "已包含" : "已排除", locked ? Gray : active ? "A6F0CE" : Gray, 11),
                    active && !locked ? "2A5345" : "454548", 6, 3);
                marker.VerticalAlignment = VerticalAlignment.Center;
                details.Children.Add(Columns("40,*,Auto", VectorIcon(item.Icon, item.Color, 27), heading, marker));
                if (locked)
                    details.Children.Add(Box(Columns("26,*", VectorIcon(PackageLock, Gray, 14), Paragraph("基础运行时依赖此包，所有桌面构建均保留。")), Inset, 10));
                else
                {
                    var choices = Row(2);
                    foreach (bool? option in new bool?[] { null, true, false })
                    {
                        if (option == null && item.Group == "调试") continue;
                        var b = Btn(option == null ? "自动" : option.Value ? "启用" : "禁用",
                            () => Change(item.Id, option), Choice(draft,item.Id) == option);
                        b.Tag = "Package." + item.Id + "." + (option?.ToString() ?? "Auto");
                        b.Width = 64;
                        b.Focusable = true;
                        choices.Children.Add(b);
                    }
                    details.Children.Add(Columns("*,Auto", Label("构建包含策略", Gray, 12), choices));
                }
                var tabs = Row(4);
                foreach (var name in new[] { "概述", "依赖关系", "包含文件" })
                {
                    var b = Btn(name, () => { tab = name; Refresh(); });
                    b.Background = Brushes.Transparent;
                    b.Foreground = Ink(tab == name ? White : Gray);
                    b.BorderThickness = new(0,0,0,2);
                    b.BorderBrush = Ink(tab == name ? Mint : "464649");
                    b.CornerRadius = default;
                    b.Focusable = true;
                    tabs.Children.Add(b);
                }
                details.Children.Add(tabs);
                if (tab == "概述")
                {
                    details.Children.Add(Paragraph(item.Description, White));
                    details.Children.Add(Label("使用说明", White, 13, true));
                    details.Children.Add(Paragraph(item.Usage));
                    if (!locked && item.Group == "渲染")
                        details.Children.Add(Paragraph("自动模式跟随项目画质设置。启用只打包资源，运行效果由画质设置决定。", Mint));
                    if (item.Id == "network")
                    {
                        details.Children.Add(Label("依赖检测", White, 13, true));
                        details.Children.Add(Paragraph(error ?? plan?.Reason ?? "无法读取依赖", error == null ? Mint : "FFBD81"));
                        var path = Path.Combine(project.Root,"Code","NetworkArena.cs");
                        var install = Btn(File.Exists(path) ? "已添加联机示例" : "添加联机示例脚本", () => { });
                        install.IsEnabled = compiler != null && project.Module is not Networking.INetworkGame && !installing && view.Game == null && !File.Exists(path);
                        Help(install, "添加联机示例脚本", "立即创建 Code/NetworkArena.cs 并重新编译。取消包设置不会删除脚本。");
                        install.Click += async (_,_) =>
                        {
                            try
                            {
                                InstallNetworkExample(Path.Combine(Program.Root, "Templates", "Sandbox", "NetworkArena.cs.template"), path);
                                draft = draft with { Network = PackageMode.Auto };
                                installing = true;
                                Dirty();
                                info = "正在编译示例…";
                                Refresh();
                                while (window.IsVisible && (compiling || scriptsPending)) await Task.Delay(100);
                                info = failed ? "编译失败，请查看控制台" : "已添加 Code/NetworkArena.cs";
                            }
                            catch (Exception ex) { info = ex.Message; }
                            finally { installing = false; if (window.IsVisible) Refresh(); }
                        };
                        details.Children.Add(install);
                    }
                }
                else if (tab == "包含文件")
                {
                    details.Children.Add(Paragraph(active ? "运行时文件与资源" : "启用此包后提供的文件与资源"));
                    foreach (var file in item.Files) details.Children.Add(Box(Label(file, White, 12), Inset, 8));
                }
                if (tab != "包含文件")
                {
                    var dep = item.Requires ?? (item.Group == "渲染" ? "vulkan" : locked ? null : "runtime");
                    void Link(string prefix, PackageInfo other)
                    {
                        var row = Columns("75,22,*,Auto", Label(prefix, Gray, 12), VectorIcon(other.Icon,other.Color,14),
                            Label(other.Title, White, 12), Label("›", Mint, 18));
                        details.Children.Add(Entry(row, () => {scope = "全部包"; search.Text = ""; SelectPackage(other);}, false, 32));
                    }
                    if (dep != null) Link("依赖", Catalogue.Single(x => x.Id == dep));
                    if (tab == "依赖关系")
                    {
                        var users = Catalogue.Where(x => x.Requires == item.Id ||
                            (item.Id == "vulkan" && x.Requires == null && x.Group == "渲染") ||
                            (item.Id == "runtime" && x.Group is "联机" or "调试" && x.Requires == null)).ToArray();
                        foreach (var user in users) Link("被依赖", user);
                        if (users.Length == 0) details.Children.Add(Paragraph("没有其他内置包依赖此项。"));
                    }
                }
                if (info != null) details.Children.Add(Paragraph(info, Mint));
            }
            int changes = Catalogue.Count(Changed);
            apply.IsEnabled = !installing && error == null;
            reset.IsEnabled = changes > 0;
            string bytes = "";
            if (plan != null)
            {
                var root = Path.Combine(Program.Root, "Players");
                var exe = new FileInfo(Path.Combine(root, plan.Variant, "Maxy.Player.exe"));
                if (exe.Exists)
                {
                    var files = plan.Assets.Select(path => new FileInfo(Path.Combine(root, "Assets", path)));
                    var total = exe.Length + files.Where(f => f.Exists).Sum(f => f.Length);
                    bytes = $"    ·    播放器与可选资源 {total/1048576d:F2} MiB";
                }
            }
            summary.Text = error ?? $"包含 {Catalogue.Count(Active)} / {Catalogue.Length}    ·    {changes} 项更改{bytes}";
            ToolTip.SetTip(summary, summary.Text);
            summary.Foreground = Ink(error == null ? Gray : "FFC17F");
        }

        refresh.Click += (_,_) => { info = null; Refresh(); };
        reset.Click += (_,_) => { draft = initial.Packages; info = null; Refresh(); };
        search.TextChanged += (_,_) => Refresh();
        window.KeyDown += (_,e) =>
        {
            if (e.Key == Key.Escape) window.Close();
            if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) search.Focus();
        };
        apply.Click += (_,_) =>
        {
            Refresh();
            if (!apply.IsEnabled) return;
            try
            {
                if (standalone)
                {
                    var current = BuildSettings.Load(project.Root);
                    if (current != initial) throw new IOException("项目设置已在外部修改，请重新打开包管理器。");
                    (initial with { Packages = draft }).Save(project.Root);
                }
                result = draft;
                window.Close();
            }
            catch (Exception e) { summary.Text = e.Message; summary.Foreground = Ink("FFBE84"); }
        };
        Refresh();
        var closed = window.ShowDialog(owner);
        if (verify != null)
        {
            async Task Capture(string name)
            {
                await Task.Delay(160);
                CheckAlignment(window, name);
                using var bmp = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height));
                bmp.Render(window);
                bmp.Save(Path.Combine(verify,name+".png"), new PngBitmapEncoderOptions());
            }
            try
            {
                await Capture("packages-core");
                if (draft != initial.Packages || !apply.IsEnabled) throw new Exception("Default package plan invalid");
                SelectPackage(Catalogue.Single(x => x.Id == "core"));
                tab = "依赖关系"; Refresh();
                if (details.GetVisualDescendants().OfType<Button>().Any(b => b.Tag is string s && s.StartsWith("Package.")))
                    throw new Exception("Core package should not have a toggle");
                await Capture("packages-locked");
                SelectPackage(Catalogue.Single(x => x.Id == "screen"));
                Change("screen", true);
                if (!PackagePlan.Resolve(project,EditableScene,draft).Assets.Contains("Shaders/probe.comp.spv"))
                    throw new Exception("Missing GI parent");
                Change("gi", false);
                if (draft.ScreenGI != false) throw new Exception("GI dependency left enabled");
                Change("web", true);
                if (!draft.WebDebug || draft.ApiOnly) throw new Exception("Missing debug API");
                Change("web", false);
                if (!draft.WebDebug || !draft.ApiOnly) throw new Exception("API-only selection lost");
                draft = initial.Packages;
                SelectPackage(Catalogue.Single(x => x.Id == "network"));
                details.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "添加联机示例脚本"))
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                for (int i=0; i<300 && installing; i++) await Task.Delay(100);
                if (installing || failed || project.Module is not Networking.INetworkGame ||
                    !PackagePlan.Resolve(project,EditableScene,draft).Network) throw new Exception("Network example failed");
                await Capture("packages-network");
                Change("network",false);
                if (apply.IsEnabled || error == null) throw new Exception("Missing package conflict");
                await Capture("packages-conflict");
                Change("network",true);
                scope = "渲染"; SelectPackage(Catalogue.Single(x => x.Id == "gi"));
                Change("gi",true);
                await Capture("packages-render");
                search.Text = "geometry";
                await Task.Delay(150);
                if (rows.Children.Count != 1 || selected.Id != "geometry") throw new Exception("Package search failed");
            }
            finally { window.Close(); }
        }
        await closed;
        return result;
    }
}
