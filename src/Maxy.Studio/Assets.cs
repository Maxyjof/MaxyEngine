using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly Dictionary<string, WriteableBitmap> assetPreviews = [];
    Action<bool>? arrangeAssetTabs;

    WriteableBitmap AssetPreview(string kind)
    {
        if (!assetPreviews.TryGetValue(kind, out var bitmap))
            assetPreviews.Add(kind, bitmap = view.Preview(kind));
        return bitmap;
    }

    void DisposeAssets()
    {
        consoleWindow?.Close();
        renderConsole = null;
        foreach (var bitmap in assetPreviews.Values) bitmap.Dispose();
        assetPreviews.Clear();
    }



    Control Assets()
    {
        const string folderIcon = "M1 3H7L9 5H17V16H1Z M1 8H17";
        const string fileIcon = "M3 1H11L16 6V17H3Z M11 1V6H16 M6 9H13 M6 12H13";
        var panel = new Grid { RowDefinitions = new("25,26,*"), Background = Ink(PanelColor), ClipToBounds = true };
        var tabs = Row(1);
        Put(panel, Box(tabs, Inset, 0), 0);
        var toolbar = Row(2);
        var filter = new TextBox
        {
            Width = 190,
            FontSize = 12,
            Foreground = Ink(White)
        };
        filter.KeyDown += (_, e) => { if (e.Key == Key.Escape) { filter.Text = ""; e.Handled = true; } };
        var searchBox = SearchField(filter, "搜索资源");
        var strip = Box(Columns("*,Auto", toolbar, searchBox), "404040", 0);
        strip.BorderBrush = Ink(Inset);
        strip.BorderThickness = new(0, 0, 0, 1);
        Put(panel, strip, 0, 1);
        var body = new Border { ClipToBounds = true };
        Put(panel, body, 0, 2);
        var treeRows = new StackPanel { Margin = new(0, 3) };
        var sidebar = Box(new ScrollViewer { Content = treeRows }, "333333", 0);
        sidebar.Width = 148;
        sidebar.BorderBrush = Ink(Inset);
        sidebar.BorderThickness = new(0, 0, 1, 0);
        var crumbs = Row(1);
        var count = Label("", Gray, 11);
        count.Margin = new(7, 0);
        var zoom = new Slider { Minimum = 32, Maximum = 100, Value = 54, Width = 180, Height = 40, MinHeight = 0, Margin = new(0) };
        ToolTip.SetTip(zoom, "缩略图大小");
        var tiles = new WrapPanel { Margin = new(4, 4) };
        var scroller = new ScrollViewer { Content = tiles };
        var browser = new Grid { RowDefinitions = new("23,*,21") };
        Put(browser, Box(new ScrollViewer
        {
            Content = crumbs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        }, "303030", 0), 0);
        Put(browser, scroller, 0, 1);
        Put(browser, Box(Columns("*,Auto", count, new Viewbox { Child = zoom, Height = 20, Width = 90, Margin = new(0, 0, 7, 0) }), "303030", 0), 0, 2);
        var workspace = Columns("Auto,*", sidebar, browser);
        var folder = project.Root;
        bool library = true, favorites = true;
        var entries = new List<(string Name, Control Icon, Action Click, string Hint)>();
        Button Flat(string text, Action click, string? icon = null)
        {
            var b = Btn(text, click);
            b.Background = Brushes.Transparent;
            b.BorderThickness = default;
            b.CornerRadius = new(0);
            b.Padding = new(6, 0);
            b.Height = 21;
            b.MinHeight = 0;
            if (icon != null)
            {
                var group = Row(5);
                group.Children.Add(VectorIcon(icon, icon == folderIcon ? "DFBE82" : Gray, 13));
                group.Children.Add(Label(text, White, 12));
                b.Content = group;
            }
            return b;
        }
        void Populate()
        {
            foreach (Button b in tiles.Children.OfType<Button>())
                if (b.Content is StackPanel stack) stack.Children.Clear();
            tiles.Children.Clear();
            var size = Math.Round(zoom.Value);
            var query = filter.Text?.Trim() ?? "";
            foreach (var e in entries)
            {
                if (!e.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                var tile = Flat("", e.Click);
                tile.Height = size + 25;
                tile.Width = size + 14;
                tile.Padding = new(2);
                var name = Label(e.Name, White, 12);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.TextAlignment = TextAlignment.Center;
                name.Width = tile.Width - 6;
                e.Icon.Width = e.Icon.Height = size;
                e.Icon.HorizontalAlignment = HorizontalAlignment.Center;
                tile.Content = new StackPanel { Spacing = 2, Children = { e.Icon, name } };
                ToolTip.SetTip(tile, e.Hint);
                tiles.Children.Add(tile);
            }
            count.Text = tiles.Children.Count + (library ? " 个预制体" : " 项");
            if (tiles.Children.Count == 0) tiles.Children.Add(Label("无可显示的资源", Gray, 12));
        }
        void Prefabs()
        {
            foreach (var definition in project.Module.Prefabs)
            {
                void Place()
                {
                    if (view.Game != null) { Log("停止试玩后再创建对象", LogLevel.Warning); return; }
                    if (definition.Unique)
                    {
                        int index = Array.FindIndex(view.Scene.Items, item => item.Kind == definition.Kind);
                        if (index >= 0)
                        {
                            view.SelectMany?.Invoke([index], false);
                            view.FrameSelection();
                            return;
                        }
                    }
                    Add(definition);
                }
                entries.Add((definition.Title, new Image { Source = AssetPreview(definition.Kind) }, Place,
                    definition.Title + (definition.Unique ? "  ·  定位或创建唯一对象" : "  ·  单击添加到场景")));
            }
        }
        var consoleView = BuildConsole();
        Grid.SetRowSpan(consoleView, 2);
        Put(panel, consoleView, 0, 1);
        consoleView.IsVisible = false;

        void FolderInExplorer()
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = false, ArgumentList = { folder } });
            }
            catch (Exception ex) { Log("打开目录失败   " + ex.Message, LogLevel.Error, ex.ToString()); }
        }
        void ShowFile(FileInfo file)
        {
            try
            {
                var ext = file.Extension.ToLowerInvariant();
                if (ext == ".cs" && HasCodeProject) { OpenSource(file.FullName); return; }
                if (ext == ".prefab") { InstantiatePrefab(file.FullName); return; }
                string header = file.Name + "   ·   " + file.Length.ToString("N0") + " B";
                var pane = new Grid { RowDefinitions = new("30,*") };
                pane.Children.Add(Columns("78,*", Btn("‹  返回", Files), Label(header, "C0C0C0", 12)));
                var source = "二进制或未知格式。可在目录中查看原始文件。";
                if (ext is ".scene" or ".cs" or ".md" or ".maxy" or ".json" or ".txt" or ".log" or ".csproj" or ".xml" or ".glsl")
                {
                    using var reader = new StreamReader(file.FullName, Encoding.UTF8, true);
                    char[] text = new char[32768];
                    int size = reader.ReadBlock(text, 0, text.Length);
                    source = new string(text, 0, size) + (reader.EndOfStream ? "" : "\n… 仅预览前 32,768 个字符");
                }
                var preview = new TextBox
                {
                    Text = source,
                    AcceptsReturn = true,
                    IsReadOnly = true,
                    FontSize = 12,
                    Foreground = Ink("E2E2E2"),
                    Background = Ink("2A2A2A"),
                    TextWrapping = TextWrapping.Wrap,
                    BorderThickness = new Thickness(0)
                };
                Grid.SetRow(preview, 1);
                pane.Children.Add(preview);
                body.Child = pane;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("读取文件失败   " + ex.Message, LogLevel.Error, ex.ToString());
            }
        }
        void Go(string? path)
        {
            library = path == null;
            folder = path ?? project.Root;
            filter.Text = "";
            Files();
        }
        void Branch(string text, int indent, Action click, bool selected, string icon = folderIcon)
        {
            var node = Flat(text, click, icon);
            node.HorizontalAlignment = node.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            node.HorizontalContentAlignment = HorizontalAlignment.Left;
            node.Padding = new(indent, 0, 0, 0);
            node.Height = 20;
            if (selected) node.Background = Ink("345D82");
            ToolTip.SetTip(node, text);
            treeRows.Children.Add(node);
        }
        void Files()
        {
            body.Child = workspace;
            entries.Clear();
            crumbs.Children.Clear();
            treeRows.Children.Clear();
            Branch("收藏", 7, () => { favorites = !favorites; Files(); }, false,
                favorites ? "M2 5L9 12L16 5" : "M5 2L12 9L5 16");
            if (favorites) Branch("预制体", 24, () => Go(null), library, Cube);
            Branch("项目文件", 7, () => Go(project.Root), !library && folder == project.Root);
            if (library)
            {
                crumbs.Children.Add(Flat("收藏", () => { favorites = true; Files(); }));
                crumbs.Children.Add(Label("›", Gray));
                crumbs.Children.Add(Flat("预制体", () => Go(null)));
                Prefabs();
            }
            else crumbs.Children.Add(Flat(project.Name, () => Go(project.Root)));
            try
            {
                var path = project.Root;
                int depth = 1;
                while (true)
                {
                    var items = new DirectoryInfo(path).EnumerateFileSystemInfos()
                        .Where(e => (e.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden)) == 0)
                        .OrderBy(e => e is not DirectoryInfo).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);
                    string? next = null;
                    foreach (var item in items)
                    {
                        bool directory = item is DirectoryInfo;
                        if (directory)
                        {
                            Branch(item.Name, 7 + depth * 16, () => Go(item.FullName), !library && item.FullName == folder);
                            if (folder == item.FullName || folder.StartsWith(item.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                                next = item.FullName;
                        }
                        if (!library && path == folder)
                            entries.Add((item.Name, FileIcon(item),
                                () => { if (directory) Go(item.FullName); else ShowFile((FileInfo)item); }, item.FullName));
                    }
                    if (next == null || path == folder) break;
                    path = next;
                    var target = path;
                    crumbs.Children.Add(Label("›", Gray));
                    crumbs.Children.Add(Flat(Path.GetFileName(target), () => Go(target)));
                    depth++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("读取目录失败   " + ex.Message, LogLevel.Error, ex.ToString());
            }
            scroller.Offset = default;
            Populate();
        }
        Control FileIcon(FileSystemInfo item)
        {
            if (item is DirectoryInfo) return VectorIcon(folderIcon, "DABC83");
            return item.Extension.ToLowerInvariant() switch
            {
                ".cs" => VectorIcon(CodeIcon, "A5D6A9"),
                ".csproj" => VectorIcon("M1 4H8L10 6H19V18H1Z M8 9L5 12L8 15 M12 9L15 12L12 15", "C4AEFF"),
                ".maxy" => VectorIcon("M1 17L4 2L10 12L16 2L19 17", "A8B5FF"),
                ".json" => VectorIcon("M7 1 Q4 1 4 5 V7 Q4 10 1 10 Q4 10 4 13 V15 Q4 19 7 19 M13 1 Q16 1 16 5 V7 Q16 10 19 10 Q16 10 16 13 V15 Q16 19 13 19", "E2C394"),
                ".scene" => VectorIcon(SceneIcon, "BBCBDF"),
                ".prefab" => VectorIcon(Cube, "89BDF2"),
                _ => VectorIcon(fileIcon, Gray)
            };
        }

        var projectTab = Flat("项目", () => { }, folderIcon);
        var consoleTab = Flat("控制台", () => { }, ConsoleIcon);
        projectTab.Click += (_, _) => Switch(false);
        consoleTab.Click += (_, _) => Switch(true);
        foreach (var tab in new[] { projectTab, consoleTab })
        {
            tab.Height = 25;
            tab.Padding = new(10, 0);
            tab.BorderThickness = new(0, 2, 0, 0);
            tabs.Children.Add(tab);
        }
        void Switch(bool console)
        {
            consoleView.IsVisible = console;
            strip.IsVisible = body.IsVisible = !console;
            projectTab.Background = Ink(console ? Inset : PanelColor);
            consoleTab.Background = Ink(console ? PanelColor : Inset);
            projectTab.BorderBrush = console ? Brushes.Transparent : Ink(Mint);
            consoleTab.BorderBrush = console ? Ink(Mint) : Brushes.Transparent;
            toolbar.Children.Clear();
            if (console) { RefreshConsole(); return; }
            toolbar.Children.Add(Flat("预制体", () => Go(null), Cube));
            toolbar.Children.Add(Flat("项目文件", () => Go(project.Root), folderIcon));
            var refresh = Flat("", Files, RefreshIcon);
            Describe(refresh, "刷新资源");
            toolbar.Children.Add(refresh);
            var browse = Flat("", FolderInExplorer, "M8 1 H17 V10 M17 1 L7 11 M6 4 H2 V17 H14 V13");
            Describe(browse, "在资源管理器中打开文件夹");
            toolbar.Children.Add(browse);
            ArrangeTools();
            Files();
        }
        filter.TextChanged += (_, _) => Populate();
        zoom.ValueChanged += (_, _) => Populate();
        void ArrangeTools()
        {
            sidebar.IsVisible = panel.Bounds.Width >= 420;
            bool narrow = panel.Bounds.Width < 280;
            if (narrow)
            {
                panel.RowDefinitions[1].Height = new GridLength(50);
                Grid.SetColumn(searchBox, 0);
                Grid.SetColumnSpan(searchBox, 2);
                toolbar.VerticalAlignment = VerticalAlignment.Top;
                searchBox.VerticalAlignment = VerticalAlignment.Bottom;
                searchBox.Margin = new(4, 0, 4, 3);
            }
            else
            {
                panel.RowDefinitions[1].Height = new GridLength(26);
                Grid.SetColumn(searchBox, 1);
                Grid.SetColumnSpan(searchBox, 1);
                toolbar.VerticalAlignment = searchBox.VerticalAlignment = VerticalAlignment.Center;
                searchBox.Margin = default;
            }
            filter.Width = narrow ? Math.Max(80, panel.Bounds.Width - 12) : Math.Clamp(panel.Bounds.Width - 258, 76, 230);
            for (int i = 2; i < toolbar.Children.Count; i++)
                toolbar.Children[i].IsVisible = panel.Bounds.Width >= 340 || (narrow && panel.Bounds.Width >= 224);
        }
        panel.SizeChanged += (_, _) => ArrangeTools();
        filter.TextChanged += (_, _) => ArrangeTools();
        refreshFiles = () => { if (body.Child == workspace) Files(); };
        arrangeAssetTabs = dual =>
        {
            consoleTab.IsVisible = !dual;
            if (dual && consoleView.IsVisible) Switch(false);
        };
        showErrors = () =>
        {
            consoleQuery = "";
            levelEnabled[(int)LogLevel.Error] = true;
            if (!dock.Dual) Switch(true);
            consoleSelected = this.entries.LastOrDefault(x => x.Level == LogLevel.Error)?.Id ?? 0;
            RefreshConsole();
        };
        showConsoleTab = () => Switch(true);
        Switch(false);
        return panel;
    }
}
