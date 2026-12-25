using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Threading;
using Maxy.Runtime;
using Avalonia.Platform.Storage;
using System.Diagnostics;
using System.Numerics;

namespace Maxy.Studio;

sealed partial class Studio : Window
{
    const string Mint = "90ABFF", White = "E9EBF3", Gray = "A4AAB9", PanelColor = "20222A", Dark = "14151B", Blue = "526DE5", Inset = "181A21";
    static SolidColorBrush Ink(string hex) => new(Color.Parse("#" + hex));
    static TextBlock Label(string text, string color = White, double size = 13, bool bold = false) => new()
    {
        Text = text,
        Foreground = Ink(color),
        FontSize = size,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };
    static StackPanel Row(double gap = 8) => new() { Orientation = Orientation.Horizontal, Spacing = gap, VerticalAlignment = VerticalAlignment.Center };
    static Border Box(Control child, string color = PanelColor, double pad = 12, double radius = 0) => new()
    {
        Child = child,
        Background = Ink(color),
        Padding = new Thickness(pad),
        CornerRadius = new CornerRadius(radius)
    };
    static Button Btn(string text, Action action, bool accent = false)
    {
        var b = new Button
        {
            Content = text,
            Background = Ink(accent ? Blue : "30333F"),
            Foreground = Ink(White),
            Padding = new Thickness(10, 5),
            FontSize = 12,
            CornerRadius = new CornerRadius(4),
            Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        b.Click += (_, _) => action();
        return b;
    }
    static void Put(Grid g, Control c, int col, int row = 0) { Grid.SetColumn(c, col); Grid.SetRow(c, row); g.Children.Add(c); }
    static Grid Columns(string columns, params Control[] controls)
    {
        var g = new Grid { ColumnDefinitions = new(columns) };
        for (int i = 0; i < controls.Length; i++) Put(g, controls[i], i);
        return g;
    }
    static Control VectorIcon(string data, string color = Gray, double size = 16) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(data),
        Stroke = Ink(color),
        StrokeThickness = 1.5,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        VerticalAlignment = VerticalAlignment.Center
    };
    const string Cube = "M1 5 L9 1 17 5 17 14 9 18 1 14 Z M1 5 L9 9 17 5 M9 9 V18";

    readonly GameProject project;
    readonly Viewport view;
    readonly StackPanel inspector = new() { Spacing = 9, Margin = new Thickness(12) }, tree = new() { Spacing = 2 };
    readonly TextBlock status = Label("", Gray, 12), stats = Label("", Gray, 11), hud = Label("", White, 14, true), hint = Label("", White, 12);
    readonly TextBox search = new() { PlaceholderText = "搜索对象", FontSize = 12 };
    readonly HashSet<Key> keys = [];
    readonly Stack<Document> undo = [], redo = [];
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly DockWorkspace dock;
    readonly Button play, pause, sceneTab, gameTab;
    readonly Border overlay, help;
    Document saved;
    Document? drag;
    bool paused, closing;
    double last, delay, nextStats;
    readonly Action<string> toolShortcut;

    public Studio(GameProject opened)
    {
        project = opened;
        Width = 1540; Height = 944; MinWidth = 1120; MinHeight = 740;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ink(Dark);
        view = new(project.Module) { Scene = saved = project.Scene };
        view.SelectMany = Select;
        view.Move = (nodes, end) =>
        {
            drag ??= view.Scene;
            if (!end) { view.Scene = drag with { Items = nodes }; return; }
            view.Scene = drag; drag = null; Edit(view.Scene with { Items = nodes });
        };
        var logo = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0 24 L6 1 L14 13 L23 1 L29 24 H22 L20 14 L14 23 L8 14 L6 24 Z"), Fill = Ink("91A4FF"), Width = 29, Height = 24 };
        var brand = Row(12);
        brand.Children.Add(logo); brand.Children.Add(Label("Maxy", White, 19, true));
        var projects = Btn(project.Name + "   ▾", () => { });
        projects.MaxWidth = 190;
        projects.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            void Item(string text, Action action)
            {
                var item = new MenuItem { Header = text }; item.Click += (_, _) => action(); menu.Items.Add(item);
            }
            Item("新建空白项目…", () => Pick(true)); Item("打开受信任项目…", () => Pick(false));
            menu.Items.Add(new Separator());
            foreach (var file in Program.Projects()) Item(Path.GetFileName(Path.GetDirectoryName(file))!, () => Switch(file));
            menu.Items.Add(new Separator());
            Item("重置布局", () => dock!.ResetLayout());
            menu.Open(projects);
        };
        brand.Children.Add(projects);
        var transport = Row(5);
        play = Btn("▶   运行", Toggle, true); pause = Btn("Ⅱ   暂停", Pause); pause.IsEnabled = false;
        transport.Children.Add(play); transport.Children.Add(pause);
        var actions = Row(6); actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Children.Add(Btn("撤销", () => Restore(undo, redo))); actions.Children.Add(Btn("重做", () => Restore(redo, undo)));
        actions.Children.Add(Btn("保存", () => Save())); actions.Children.Add(Btn("导出游戏 ↗", Export, true));

        var tabs = Row(4);
        sceneTab = Btn("场景", () => Tab(false)); gameTab = Btn("游戏", () => Tab(true));
        tabs.Children.Add(sceneTab); tabs.Children.Add(gameTab);
        var tools = Row(4); tools.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var tool in new[] { "移动", "旋转", "缩放" })
        {
            var b = Btn(tool, () => SetTool(tool)); tools.Children.Add(b);
        }
        void SetTool(string name)
        {
            view.Tool = name;
            foreach (var b in tools.Children.OfType<Button>()) b.Background = Ink((string?)b.Content == name ? "3D5087" : "30333F");
            view.InvalidateVisual();
        }
        toolShortcut = SetTool;
        SetTool("移动");
        tools.Children.Add(Btn("网格", () => { view.GridVisible = !view.GridVisible; view.InvalidateVisual(); }));
        tools.Children.Add(Btn("复位", view.Reset));
        var screen = new Grid { ClipToBounds = true }; screen.Children.Add(view);
        overlay = Box(hud, "DE181C29", 10, 6); help = Box(hint, "DE181C29", 8, 6);
        foreach (var box in new[] { overlay, help })
        {
            box.Margin = new Thickness(14); box.HorizontalAlignment = HorizontalAlignment.Center;
            box.VerticalAlignment = box == overlay ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            box.IsHitTestVisible = false; screen.Children.Add(box);
        }
        var center = new Grid { RowDefinitions = new("44,*") };
        Put(center, Box(Columns("Auto,*", tabs, tools), PanelColor, 6), 0); Put(center, screen, 0, 1);
        search.TextChanged += (_, _) => Tree();
        var hierarchy = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new Thickness(8) };
        Put(hierarchy, search, 0); Put(hierarchy, new ScrollViewer { Content = tree, Margin = new Thickness(0, 8) }, 0, 1);
        var commands = Row(4);
        var plus = Btn("＋ 添加", () => { }, true);
        plus.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            foreach (var p in project.Module.Prefabs)
            {
                var item = new MenuItem { Header = p.Title }; item.Click += (_, _) => Add(p); menu.Items.Add(item);
            }
            menu.Open(plus);
        };
        commands.Children.Add(plus); commands.Children.Add(Btn("复制", Duplicate)); commands.Children.Add(Btn("删除", Delete));
        Put(hierarchy, commands, 0, 2);
        Closing += (_, e) => { if (!closing && saved != view.Scene) { e.Cancel = true; Dispatcher.UIThread.Post(async () => { if (await CanLeave()) { closing = true; Close(); } }); } };
        dock = new(this, hierarchy, center, new ScrollViewer { Content = inspector }, Assets(), Path.Combine(Program.Root, "layout.json"));
        var root = new Grid { RowDefinitions = new("54,*,28") };
        transport.HorizontalAlignment = HorizontalAlignment.Center;
        Put(root, Box(Columns("*,Auto,*", brand, transport, actions), Inset, 10), 0);
        Put(root, dock, 0, 1);
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        Put(root, Box(Columns("Auto,*,Auto", Label("  VULKAN   /   0.3     ", Mint, 11, true), status, stats), Inset, 5), 0, 2);
        Content = root;
        var initial = Array.FindIndex(view.Scene.Items, n => n.Components.Count > 0);
        Select(view.Scene.Items.Length > 0 ? [Math.Max(initial, 0)] : [], false); Tab(false);
        Log(project.Name + "   ·   " + view.Adapter);
        KeyDown += KeyPressed; KeyUp += (_, e) => keys.Remove(e.Key); Deactivated += (_, _) => keys.Clear();
        timer.Tick += (_, _) => { try { Frame(); } catch (Exception e) { if (view.Game != null) Toggle(); Log(e.GetBaseException().Message); } };
        Opened += (_, _) => { timer.Start(); if (Program.Args.Contains("--verify")) Verify(); };
        Closed += (_, _) => { timer.Stop(); view.Game?.Dispose(); DisposeAssets(); view.Dispose(); project.Dispose(); };
    }

    void Tree()
    {
        tree.Children.Clear();
        var items = view.Scene.Items;
        tree.Children.Add(Box(Label("▾   " + Path.GetFileNameWithoutExtension(project.ScenePath) + "    ·    " + items.Length, Gray, 12, true), PanelColor, 6));
        var grouped = items.Select((node, i) => (node, i)).ToLookup(pair => pair.node.Parent);
        void Branch(Guid? parent, int depth)
        {
            foreach (var (n, i) in grouped[parent])
            {
                if (n.Name.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase))
                {
                    var selected = view.Selection.Contains(i);
                    var line = Row(9); line.Margin = new Thickness(5 + depth * 13, 0, 0, 0);
                    line.Children.Add(VectorIcon(Cube, project.Module.Prefabs.First(p => p.Kind == n.Kind).Tint, 13));
                    line.Children.Add(Label(n.Name, selected ? White : "CFD3E1", 13, selected));
                    var cell = Box(line, selected ? "3D5087" : PanelColor, 6, 4);
                    cell.PointerPressed += (_, e) =>
                    {
                        Select([i], e.KeyModifiers.HasFlag(KeyModifiers.Control));
                        if (e.ClickCount == 2) view.FrameSelection();
                        view.Focus();
                    };
                    tree.Children.Add(cell);
                }
                Branch(n.Id, depth + 1);
            }
        }
        Branch(null, 0);
    }
    void Select(int[] indices, bool additive)
    {
        if (!additive) view.Selection.Clear();
        foreach (int i in indices) if ((uint)i < view.Scene.Items.Length && !view.Selection.Add(i) && additive) view.Selection.Remove(i);
        view.Selected = view.Selection.LastOrDefault(-1);
        Refresh();
    }
    void Refresh()
    {
        Title = $"{(saved != view.Scene ? "* " : "")}{project.Name}   /   Maxy 0.3";
        Tree(); Inspect(); view.InvalidateVisual();
    }
    bool Locked()
    {
        if (view.Game == null) return false;
        Log("请先停止运行再编辑场景"); return true;
    }
    void Edit(Document next)
    {
        if (Locked()) { Refresh(); return; }
        try { next.Validate(); }
        catch (Exception e) { Log(e.Message); Refresh(); return; }
        undo.Push(view.Scene); redo.Clear(); view.Scene = next;
        view.Selection.RemoveWhere(i => i >= next.Items.Length);
        if (view.Selected >= next.Items.Length) view.Selected = -1;
        Refresh();
    }
    void Restore(Stack<Document> source, Stack<Document> destination)
    {
        if (Locked() || !source.TryPop(out var doc)) return;
        destination.Push(view.Scene); view.Scene = doc; Select([], false);
    }
    void Add(Prefab p)
    {
        if (Locked()) return;
        var items = view.Scene.Items;
        if (p.Unique && items.Any(n => n.Kind == p.Kind)) { Log(p.Title + " 只能有一个"); return; }
        Tab(false); search.Text = "";
        var node = new Node(p.Title + " " + (items.Count(n => n.Kind == p.Kind) + 1), p.Kind);
        Edit(view.Scene with { Items = [.. items, node] }); Select([items.Length], false);
    }
    void Duplicate()
    {
        if (Locked()) return;
        var nodes = view.Scene.Items;
        var copies = view.Selection.Select(i => nodes[i]).Where(n => !project.Module.Prefabs.First(p => p.Kind == n.Kind).Unique).ToArray();
        if (copies.Length == 0) return;
        var ids = copies.ToDictionary(n => n.Id, _ => Guid.NewGuid());
        var added = copies.Select(n => n with
        {
            Id = ids[n.Id],
            Name = n.Name + " 副本",
            X = n.X + 1,
            Parent = n.Parent is Guid g && ids.TryGetValue(g, out var parent) ? parent : n.Parent
        });
        Edit(view.Scene with { Items = [.. nodes, .. added] }); Select(Enumerable.Range(nodes.Length, copies.Length).ToArray(), false);
    }
    void Delete()
    {
        if (Locked() || view.Selection.Count == 0) return;
        var nodes = view.Scene.Items;
        var ids = view.Selection.Select(i => nodes[i].Id).ToHashSet();
        var remaining = nodes.Where(n => !ids.Contains(n.Id)).Select(n => n.Parent is Guid id && ids.Contains(id) ? n with { Parent = null } : n).ToArray();
        Edit(view.Scene with { Items = remaining }); Select([], false);
    }

    bool Save()
    {
        try
        {
            project.Module.Validate(view.Scene);
            Playback.ValidateComponents(project.Module, view.Scene);
            view.Scene.Save(project.ScenePath); saved = view.Scene; Refresh(); Log("场景已保存   ·   " + project.ScenePath); return true;
        }
        catch (Exception e) { Log(e.Message); return false; }
    }
    void Export()
    {
        try
        {
            var file = ProjectFiles.Export(project, view.Scene, Program.Root);
            Log("已导出   ·   " + file);
            Process.Start(new ProcessStartInfo(Path.GetDirectoryName(file)!) { UseShellExecute = true });
        }
        catch (Exception e) { Log(e.Message); }
    }
    async Task<bool> CanLeave()
    {
        if (saved == view.Scene) return true;
        var dialog = new Window { Title = "未保存的场景", Width = 400, Height = 155, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var column = new StackPanel { Spacing = 22, Margin = new Thickness(22) };
        column.Children.Add(Label("是否保存对当前场景的修改？", White, 15, true));
        var buttons = Row(10);
        buttons.Children.Add(Btn("保存并继续", () => dialog.Close(Save()), true));
        buttons.Children.Add(Btn("放弃修改", () => dialog.Close(true)));
        buttons.Children.Add(Btn("取消", () => dialog.Close(false)));
        column.Children.Add(buttons); dialog.Content = column;
        return await dialog.ShowDialog<bool>(this);
    }
    async void Pick(bool create)
    {
        try
        {
            if (create)
            {
                var selection = await StorageProvider.OpenFolderPickerAsync(new() { Title = "选择空文件夹" });
                if (selection.FirstOrDefault()?.TryGetLocalPath() is string path) Switch(ProjectFiles.Create(Program.Root, path));
            }
            else
            {
                var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "仅打开可信项目，项目会执行 C# 代码", FileTypeFilter = [new FilePickerFileType("Maxy") { Patterns = ["*.maxy"] }] });
                if (files.FirstOrDefault()?.TryGetLocalPath() is string file) Switch(file);
            }
        }
        catch (Exception e) { Log(e.Message); }
    }
    async void Switch(string manifest)
    {
        if (!await CanLeave()) return;
        try
        {
            dock.SaveLayout();
            var opened = GameProject.Open(manifest);
            Studio next;
            try { next = new Studio(opened); } catch { opened.Dispose(); throw; }
            next.Show();
            if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime life) life.MainWindow = next;
            closing = true; Close();
        }
        catch (Exception e)
        {
            if (Program.Args.Contains("--verify")) { File.WriteAllText(Path.Combine(Program.Root, "verify-error.log"), e.ToString()); Environment.Exit(2); }
            Log(e.GetBaseException().Message);
        }
    }
    void Tab(bool game)
    {
        view.GameTab = game;
        gameTab.Background = Ink(game ? "3D5087" : "30333F"); sceneTab.Background = Ink(!game ? "3D5087" : "30333F");
        overlay.IsVisible = help.IsVisible = game && view.Game != null;
        view.Focus(); view.InvalidateVisual();
    }
    void Toggle()
    {
        if (view.Game == null)
        {
            try
            {
                project.Module.Validate(view.Scene);
                view.Game = Playback.Start(project.Module, view.Scene);
                view.Time = delay = 0; last = clock.Elapsed.TotalSeconds;
                play.Content = "■   停止"; pause.IsEnabled = true;
                Log("运行中   ·   F5 停止，空格暂停，R 重开"); Tab(true);
            }
            catch (Exception e) { Log(e.GetBaseException().Message); return; }
        }
        else
        {
            view.Game.Dispose(); view.Game = null; keys.Clear();
            paused = false; pause.IsEnabled = false; pause.Content = "Ⅱ   暂停"; play.Content = "▶   运行";
            Tab(false); Log("已停止   ·   场景已恢复");
        }
        inspector.IsEnabled = view.Game == null;
    }
    void Pause()
    {
        if (view.Game == null) return;
        paused = !paused; pause.Content = paused ? "▷   继续" : "Ⅱ   暂停"; keys.Clear(); view.Focus();
    }
    void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5) { Toggle(); e.Handled = true; return; }
        if (e.Source is TextBox) return;
        if (view.Game != null)
        {
            if (!keys.Add(e.Key)) return;
            if (e.Key == Key.Space) Pause();
            if (e.Key == Key.Escape) Toggle();
            if (e.Key == Key.R) { Toggle(); Toggle(); }
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Key == Key.S) Save();
            if (e.Key == Key.D) Duplicate();
            if (e.Key == Key.Z) Restore(undo, redo);
            if (e.Key == Key.Y) Restore(redo, undo);
        }
        else if (e.Key == Key.Delete) Delete();
        else if (e.Key == Key.F) view.FrameSelection();
        else if (e.Key == Key.W) toolShortcut("移动");
        else if (e.Key == Key.E) toolShortcut("旋转");
        else if (e.Key == Key.R) toolShortcut("缩放");
    }
    void Frame()
    {
        var now = clock.Elapsed.TotalSeconds;
        if (view.Game is { } session)
        {
            if (!paused && session.Result == null)
            {
                delay += Math.Min(now - last, .1);
                int KeyState(Key a, Key b) => keys.Contains(a) || keys.Contains(b) ? 1 : 0;
                var input = new Vector2(KeyState(Key.D, Key.Right) - KeyState(Key.A, Key.Left), KeyState(Key.S, Key.Down) - KeyState(Key.W, Key.Up));
                if (input.LengthSquared() > 1) input = Vector2.Normalize(input);
                while (delay >= 1d / 60 && session.Result == null)
                {
                    session.Step(input); view.Time += 1d / 60; delay -= 1d / 60;
                }
                if (view.GameTab) view.InvalidateVisual();
            }
            hud.Text = session.Hud; hint.Text = paused ? "已暂停   /   空格继续" : session.Result is { } result ? result + "   /   R 重开" : session.Hint;
        }
        last = now;
        if (now > nextStats)
        {
            stats.Text = $"{view.PixelWidth} × {view.PixelHeight}     {view.TriangleCount:N0} tris     {(view.Cached ? "缓存" : view.FrameMilliseconds.ToString("F2") + " ms")}  ";
            nextStats = now + .4;
        }
    }
    async void Verify()
    {
        try
        {
            var dir = Path.Combine(Program.Root, "Verification", project.ModuleName); Directory.CreateDirectory(dir);
            void Shot(string name)
            {
                using var bmp = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
                bmp.Render(this); bmp.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
            }
            await Task.Delay(800); Shot("editor");
            var p = project.Module.Prefabs.First(x => !x.Unique);
            Add(p); Delete(); Restore(undo, redo); Restore(undo, redo);
            if (view.Scene != saved) throw new Exception("Undo failed");
            if (saved.Items.Length > 1) { Select([0, 1], false); view.Yaw = -.5f; view.GridVisible = true; view.InvalidateVisual(); await Task.Delay(220); Shot("selection"); }
            Toggle();
            if (view.Game == null) throw new Exception(status.Text);
            keys.Add(Key.W); await Task.Delay(900); Pause(); Pause(); Shot("game"); Toggle();
            Toggle(); if (view.Game == null) throw new Exception(status.Text); Toggle();
            var build = ProjectFiles.Export(project, saved, Program.Root);
            File.WriteAllText(Path.Combine(dir, "verified.txt"), build);
            if (Program.VerifyQueue.TryDequeue(out var next)) { Switch(next); return; }
            closing = true; Close();
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(Program.Root, "verify-error.log"), e.ToString()); Environment.Exit(2); }
    }
}
