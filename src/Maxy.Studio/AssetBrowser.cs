using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class AssetBrowser : Grid, IDisposable
    {
        public const string FolderIcon = "M1 3H7L9 5H17V16H1Z M1 8H17";
        const string FileIcon = "M3 1H11L16 6V17H3Z M11 1V6H16 M6 9H13 M6 12H13";
        const string ListIcon = "M1 3H4 M7 3H19 M1 10H4 M7 10H19 M1 17H4 M7 17H19";
        const string TileIcon = "M1 1H8V8H1Z M12 1H19V8H12Z M1 12H8V19H1Z M12 12H19V19H12Z";
        const string FilterIcon = "M1 3H19L12 10V16L8 18V10Z";
        const string StarIcon = "M10 1L12.9 6.7L19 7.7L14.5 12L15.6 18.5L10 15.5L4.4 18.5L5.5 12L1 7.7L7.1 6.7Z";
        readonly Studio studio;
        readonly StackPanel tree = new() { Margin = new(0, 3) };
        readonly StackPanel crumbs = Row(1);
        readonly TextBlock count = Label("", Gray, 11);
        readonly WrapPanel tiles = new() { Margin = new(4) };
        readonly ScrollViewer scroller, pathBar;
        readonly TextBox filter = new() { FontSize = 12 };
        readonly Slider zoom = new() { Minimum = 32, Maximum = 100, Value = 54, Width = 180, Height = 40, MinHeight = 0 };
        readonly Button previous, next, up, mode, types, source, create;
        readonly HashSet<string> expanded = new(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> favorites = new(StringComparer.OrdinalIgnoreCase);
        readonly List<string?> history = [null];
        readonly List<(Item Item, Button Button)> buttons = [];
        readonly Border preview = new() { IsVisible = false, Background = Ink(PanelColor) };
        readonly Grid browser;
        IReadOnlyList<Item> visible = [];
        string? selected;
        int current, limit = 192;
        bool list, narrow;
        string? Folder => history[current];
        string Root => studio.project.Root;

        static Button Flat(string text, Action run, string hint, string? icon = null, int size = 13)
        {
            var b = Btn(text, run);
            b.Background = Brushes.Transparent;
            b.BorderThickness = default;
            b.Padding = new(icon != null && text.Length == 0 ? 4 : 6, 0);
            b.Height = 22;
            b.MinWidth = b.MinHeight = 0;
            if (icon != null) b.Content = Caption(icon, text, White, size);
            Describe(b, hint);
            return b;
        }

        public AssetBrowser(Studio owner)
        {
            studio = owner;
            expanded.Add(Root);
            Focusable = true;
            ClipToBounds = true;
            Background = Ink(PanelColor);
            RowDefinitions = new("26,*,22");
            previous = Flat("", () => Travel(-1), "后退   Alt+←", "M13 2L5 10L13 18", 12);
            next = Flat("", () => Travel(1), "前进   Alt+→", "M6 2L14 10L6 18", 12);
            up = Flat("", ParentFolder, "上一级   Backspace", "M2 9L10 1L18 9 M10 1V18");
            source = Flat("", () => Navigate(Folder == null ? Root : null), "项目文件");
            create = Flat("", () => Menu(create!, null, true), "创建与资源选项", "M2 10H18 M10 2V18");
            var refresh = Flat("", Reload, "刷新   Ctrl+R", RefreshIcon);
            var commands = Row(1);
            foreach (var b in new[] { create, previous, next, up, source, refresh }) commands.Children.Add(b);
            types = Flat("", TypeMenu, "按类型筛选", FilterIcon);
            var field = SearchField(filter, "搜索资源");
            Help(filter, "搜索资源", "在当前文件夹和子文件夹中按文件名搜索，或按名称和类型搜索预制体。Ctrl+F 聚焦，Enter 选中首项，Esc 清空关键词。");
            Help(refresh, "刷新资源", "按 Ctrl+R 重新读取当前目录，查看在外部工具中新增或修改的文件。");
            var strip = Columns("Auto,*,Auto", commands, field, types);
            var stripBox = Box(strip, "404040", 0);
            stripBox.Padding = new(3, 0);
            stripBox.BorderBrush = Ink(Inset);
            stripBox.BorderThickness = new(0, 0, 0, 1);
            Put(this, stripBox, 0);
            var sidebar = Box(new ScrollViewer { Content = tree }, "333436", 0);
            sidebar.Width = 166;
            sidebar.BorderBrush = Ink(Inset);
            sidebar.BorderThickness = new(0, 0, 1, 0);
            pathBar = new ScrollViewer
            {
                Content = crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            scroller = new ScrollViewer { Content = tiles, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            browser = new Grid { RowDefinitions = new("24,*"), ClipToBounds = true };
            Put(browser, Box(pathBar, "303133", 0), 0);
            Put(browser, scroller, 0, 1);
            Put(this, Columns("Auto,*", sidebar, browser), 0, 1);
            mode = Flat("", () => { list = !list; Populate(); }, "列表视图", ListIcon);
            Help(zoom, "缩略图大小", "拖动调节资源预览大小。在列表模式下拖动会切换到缩略图模式。");
            count.Margin = new(7, 0);
            count.TextTrimming = TextTrimming.CharacterEllipsis;
            var slider = new Viewbox { Child = zoom, Height = 19, Width = 83, Margin = new(0, 0, 6, 0) };
            Put(this, Box(Columns("*,Auto,Auto", count, mode, slider), "303133", 0), 0, 2);
            Put(this, preview, 0);
            SetRowSpan(preview, 3);
            SizeChanged += (_, _) =>
            {
                sidebar.IsVisible = Bounds.Width >= 460;
                narrow = Bounds.Width < 385;
                RowDefinitions[0].Height = new(narrow ? 51 : 26);
                strip.RowDefinitions = new(narrow ? "25,25" : "*");
                SetRow(field, narrow ? 1 : 0);
                SetColumn(field, narrow ? 0 : 1);
                SetColumnSpan(field, narrow ? 3 : 1);
                refresh.IsVisible = Bounds.Width >= 231;
                up.IsVisible = Bounds.Width >= 208;
                slider.IsVisible = Bounds.Width >= 190;
                SourceLabel();
            };
            browser.SizeChanged += (_, e) => { if (list && e.WidthChanged) Populate(); };
            zoom.ValueChanged += (_, _) => { list = false; Populate(); };
            filter.TextChanged += (_, _) => Search();
            filter.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { filter.Text = ""; Focus(); e.Handled = true; }
                if (e.Key == Key.Enter && active == null && visible.Count > 0) { Focus(); SelectItem(visible[0]); e.Handled = true; }
            };
            KeyDown += NavigateKey;
            scroller.Background = Brushes.Transparent;
            scroller.PointerPressed += (_, e) =>
            {
                if (e.Source is Visual origin && (origin is Button or ScrollBar or Thumb ||
                    origin.FindAncestorOfType<Button>() != null || origin.FindAncestorOfType<ScrollBar>() != null)) return;
                Focus();
                SelectItem(null);
                if (e.GetCurrentPoint(scroller).Properties.IsRightButtonPressed) Menu(scroller, null);
                e.Handled = true;
            };
        }

        void SourceLabel()
        {
            bool library = Folder == null;
            bool small = Bounds.Width < 186;
            string name = library ? "项目文件" : "预制体";
            source.Content = Caption(library ? FolderIcon : Cube, small ? "" : name, library ? "DFBE82" : "B0CDEE", 13);
            Describe(source, "切换至" + name);
            filter.PlaceholderText = library ? "搜索预制体" : "搜索当前目录及子目录";
        }

        void NavigateKey(object? sender, KeyEventArgs e)
        {
            if (e.Handled || filter.IsKeyboardFocusWithin) return;
            if (preview.IsVisible)
            {
                if (e.Key is Key.Escape or Key.Back) { ClosePreview(); e.Handled = true; }
                return;
            }
            if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
                Travel(e.Key == Key.Left ? -1 : 1);
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F) { filter.Focus(); filter.SelectAll(); }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.R) Reload();
            else if (e.KeyModifiers != KeyModifiers.None) return;
            else if (e.Key == Key.Back) ParentFolder();
            else if (e.Key == Key.Escape) SelectItem(null);
            else if (active != null) return;
            else if (e.Key == Key.Enter && buttons.FirstOrDefault(b => b.Item.Key == selected).Item is { } item) Open(item);
            else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down && buttons.Count > 0)
            {
                int index = buttons.FindIndex(b => b.Item.Key == selected);
                int cols = list ? 1 : Math.Max(1, (int)(tiles.Bounds.Width / buttons[0].Button.Width));
                int step = e.Key switch { Key.Down => cols, Key.Up => -cols, Key.Left => -1, _ => 1 };
                int nextIndex = index < 0 ? 0 : Math.Clamp(index + step, 0, buttons.Count - 1);
                SelectItem(buttons[nextIndex].Item);
                buttons[nextIndex].Button.BringIntoView();
            }
            else return;
            e.Handled = true;
        }

        void SelectItem(Item? item)
        {
            selected = item?.Key;
            foreach (var pair in buttons)
                pair.Button.Background = pair.Item.Key == selected ? Ink("315D87") : Brushes.Transparent;
            var total = visible.Count + (Folder == null ? " 个预制体" : " 项");
            if (Folder != null && category != 0) total = Categories[category] + "   ·   " + total;
            count.Text = item == null ? total : total + "   ·   " + item.Title;
            ToolTip.SetTip(count, item == null ? total : item.Hint);
        }

        void Populate()
        {
            tiles.Children.Clear();
            buttons.Clear();
            mode.Content = VectorIcon(list ? TileIcon : ListIcon, Gray, 13);
            Describe(mode, list ? "切换到缩略图" : "切换到列表");
            var size = Math.Round(zoom.Value);
            foreach (var item in visible.Take(limit))
            {
                var tile = Flat("", () => { Focus(); SelectItem(item); }, item.Hint);
                tile.Height = list ? 24 : size + 27;
                tile.Width = list ? Math.Max(80, browser.Bounds.Width - 22) : size + 17;
                tile.Padding = new(2);
                var title = Label(item.Title, White, 12);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                var icon = Icon(item, list ? 16 : size);
                if (list)
                {
                    bool path = Searching && item.Path != null;
                    var info = Label(path ? Path.GetRelativePath(Folder!, item.Path!) : item.Type, Gray, 11);
                    info.TextTrimming = TextTrimming.CharacterEllipsis;
                    info.TextAlignment = TextAlignment.Right;
                    bool showInfo = tile.Width > 265;
                    info.IsVisible = showInfo;
                    var line = Columns(showInfo ? "24,3*,2*" : "24,*,0", icon, title, info);
                    line.Width = tile.Width - 14;
                    tile.Content = line;
                }
                else
                {
                    title.TextAlignment = TextAlignment.Center;
                    title.Width = tile.Width - 6;
                    tile.Content = new StackPanel { Spacing = 2, Children = { icon, title } };
                }
                tile.DoubleTapped += (_, e) => { e.Handled = true; Open(item); };
                tile.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(tile).Properties.IsRightButtonPressed) return;
                    Focus(); SelectItem(item); Menu(tile, item); e.Handled = true;
                };
                buttons.Add((item, tile));
                tiles.Children.Add(tile);
            }
            if (visible.Count > limit)
                tiles.Children.Add(Flat("显示更多…", () => { limit += 192; Populate(); }, "继续加载 192 项"));
            if (visible.Count == 0) tiles.Children.Add(Box(Label(Searching ? "没有匹配项" : "此处暂无资源", Gray, 12), PanelColor, 6));
            SelectItem(buttons.FirstOrDefault(b => b.Item.Key == selected).Item);
        }

        Control Icon(Item item, double size)
        {
            if (item.Definition != null)
                return new Image { Source = studio.AssetPreview(item.Definition.Kind), Height = size, Width = size };
            var (path, tint) = item.Type switch
            {
                "文件夹" => (FolderIcon, "DABC83"),
                "C# 脚本" => (CodeIcon, "A5D6A9"),
                "预制体" => (Cube, "89BDF2"),
                "场景" => (SceneIcon, "BBCBDF"),
                "图片" => (PictureIcon, "AFD6C1"),
                "配置" => (GearIcon, "E2C394"),
                _ => (FileIcon, "CBCFD5")
            };
            return new Grid
            {
                Width = size, Height = size,
                Children = { VectorIcon(path, tint, size < 24 ? 15 : size * .68) }
            };
        }
    }
}
