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
    const string Mint = EditorTheme.Accent, White = EditorTheme.Text, Gray = EditorTheme.Secondary,
        PanelColor = EditorTheme.Panel, Dark = EditorTheme.Seam, Blue = EditorTheme.Selection, Inset = EditorTheme.Inset;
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
            Background = Ink(accent ? Blue : EditorTheme.ButtonFace),
            Foreground = Ink(White),
            Padding = new Thickness(10, 5),
            FontSize = EditorTheme.ControlFont,
            CornerRadius = EditorTheme.ControlRadius,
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
    // Centre the actual path, including asymmetric whitespace in extension artwork.
    // Keeping the transform on the geometry leaves the stroke in device-independent units.
    internal static Control VectorIcon(string data, string color = Gray, double size = 16)
    {
        var shape = Geometry.Parse(data);
        var bounds = shape.Bounds;
        double stroke = size <= 13 ? 1.25 : 1.5;
        double span = Math.Max(bounds.Width, bounds.Height);
        double scale = span > 0 ? (size - stroke) / span : 1;
        shape.Transform = new MatrixTransform(new Matrix(scale, 0, 0, scale,
            size / 2 - bounds.Center.X * scale, size / 2 - bounds.Center.Y * scale));
        return new Avalonia.Controls.Shapes.Path
        {
            Data = shape, Stroke = Ink(color), StrokeThickness = stroke,
            Width = size, Height = size, Stretch = Stretch.None,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
    }
    const string Cube = "M1 5 L9 1 17 5 17 14 9 18 1 14 Z M1 5 L9 9 17 5 M9 9 V18";

    GameProject project;
    readonly FileStream projectLease;
    readonly Border menuHost = new();
    readonly Viewport view;
    readonly StackPanel inspector = new() { Spacing = 0, Margin = new Thickness(0) }, tree = new() { Spacing = 0 };
    readonly TextBlock status = Label("", Gray, 12), stats = Label("", Gray, 11), hud = Label("", White, 14, true), hint = Label("", White, 12);
    readonly TextBox search = new() { PlaceholderText = "搜索对象", FontSize = 12 };
    readonly HashSet<Key> keys = [];
    sealed record EditState(Document Scene, Guid[] Selected);
    readonly Stack<EditState> editUndo = [], editRedo = [], playUndo = [], playRedo = [];
    Stack<EditState> undo => view.Game == null ? editUndo : playUndo;
    Stack<EditState> redo => view.Game == null ? editRedo : playRedo;
    Document? beforePlay;
    Document EditableScene => beforePlay ?? view.Scene;
    bool stepRequested;
    EditState CaptureEdit() => new(view.Scene, view.Selection.Select(i => view.Scene.Items[i].Id).ToArray());
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly DockWorkspace dock;
    readonly Button play, pause, sceneTab, gameTab;
    readonly Border overlay, help;
    Document saved;
    Document? drag;
    bool paused, closing;
    double last, delay, nextStats, previousSample, simulationCpu;
    int simulationSteps;
    void Simulate(IPlaySession session, Vector2 input)
    {
        long start = Stopwatch.GetTimestamp();
        session.Step(input);
        simulationCpu += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        simulationSteps++;
        view.Time += 1d / 60;
    }
    readonly Action<string> toolShortcut;
    readonly StackPanel sceneCommands, sceneExtras;

    void ApplyLighting(Maxy.Rendering.LightingSettings lighting)
    {
        view.Lighting = lighting;
        if (second != null) second.Lighting = lighting;
    }

    public Studio(GameProject opened)
    {
        project = opened;
        projectLease = File.Open(opened.Manifest, FileMode.Open, FileAccess.Read, FileShare.Read);
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        Width = 1540; Height = 944; MinWidth = 1120; MinHeight = 740;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ink(Dark);
        view = new(project.Module) { Scene = saved = project.Scene };
        view.SelectMany = Select;
        view.Move = (nodes, end) =>
        {
            drag ??= view.Scene;
            if (end && ReferenceEquals(nodes, drag.Items))
            {
                view.Scene = drag; drag = null; view.InvalidateVisual(); return;
            }
            if (!end) { view.Scene = drag with { Items = nodes }; return; }
            view.Scene = drag; drag = null; Edit(view.Scene with { Items = nodes });
        };
        var logo = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0 24 L6 1 L14 13 L23 1 L29 24 H22 L20 14 L14 23 L8 14 L6 24 Z"), Fill = Ink("91A4FF"), Width = 21, Height = 18, Stretch = Stretch.Uniform };
        var brand = Row(6);
        brand.Children.Add(logo); brand.Children.Add(Label("Maxy", White, 14, true)); brand.Children.Add(Divider());
        var projects = Btn("", () => { });
        var projectName = Label(project.Name, White, 12, true);
        projectName.MaxWidth = 136;
        projectName.TextTrimming = TextTrimming.CharacterEllipsis;
        projects.Content = Columns("Auto,13", projectName, VectorIcon(ChevronIcon, Gray, 7));
        projects.Background = Ink("414244");
        projects.MaxWidth = 170; projects.Height = 22; projects.Padding = new(7, 1);
        Describe(projects, $"{project.Name}    ·    新建、打开或切换项目");
        projects.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            void Item(string text, Action action)
            {
                var item = new MenuItem { Header = text }; item.Click += (_, _) => action(); menu.Items.Add(item);
            }
            Item("项目管理…", ShowWelcome);
            Item("新建空白项目…", () => Pick(true)); Item("打开受信任项目…", () => Pick(false));
            menu.Items.Add(new Separator());
            foreach (var file in Program.Projects()) Item(Path.GetFileName(Path.GetDirectoryName(file))!, () => Switch(file));
            menu.Items.Add(new Separator());
            Item("重置布局", () => dock!.ResetLayout());
            menu.Open(projects);
        };
        brand.Children.Add(projects);
        uiSwitch.Content = "UI 设计";
        uiSwitch.Height = 22;
        uiSwitch.Padding = new(9, 1);
        Describe(uiSwitch, "在场景与 UI 设计之间切换，保留未保存的布局。");
        uiSwitch.Click += (_, _) => { if (Designing) SetDesigning(false); else OpenUIDesigner(); };
        brand.Children.Add(uiSwitch);
        var stateBadge = Row(5);
        stateBadge.Margin = new Thickness(5, 0, 0, 0);
        stateBadge.Children.Add(stateLight);
        stateBadge.Children.Add(fileState);
        brand.Children.Add(stateBadge);
        brand.Children.Add(restorePanel);
        var transport = Row(1);
        play = Command(PlayPath, "运行", "运行项目   F5", Toggle, true);
        pause = Command(PausePath, "暂停", "暂停或继续   空格", Pause);
        advance = Command("M2 2 L13 10 2 18 Z M17 2 V18", "", "单帧步进", OneStep);
        play.Width = pause.Width = advance.Width = 38;
        play.Height = pause.Height = advance.Height = 23;
        play.CornerRadius = new(3, 0, 0, 3);
        pause.CornerRadius = default;
        advance.CornerRadius = new(0, 3, 3, 0);
        Transport();
        transport.Children.Add(play); transport.Children.Add(pause); transport.Children.Add(advance);
        var multiplayer = Command(PlayersIcon, "联机", "多人试玩   ·   本机服务器、玩家窗口与网络模拟", Multiplayer);
        multiplayer.Margin = new(5, 0, 0, 0);
        multiplayer.Height = 23;
        transport.Children.Add(multiplayer);
        var actions = Row(2); actions.HorizontalAlignment = HorizontalAlignment.Right;
        back = Command("M7 3 L1 9 7 15 M1 9 H12 Q19 9 19 18", "", "撤销   Ctrl + Z", () => Restore(undo, redo));
        forward = Command("M13 3 L19 9 13 15 M19 9 H8 Q1 9 1 18", "", "重做   Ctrl + Y", () => Restore(redo, undo));
        back.CornerRadius = new(2, 0, 0, 2);
        forward.CornerRadius = new(0, 2, 2, 0);
        actions.Children.Add(back); actions.Children.Add(forward);
        actions.Children.Add(Command(DiskPath, "保存", "保存场景   Ctrl + S", () => Save()));
        actions.Children.Add(Divider());
        actions.Children.Add(Command(BookPath, "", "快速入门   F1", () => Guide(!tutorial.IsVisible)));
        actions.Children.Add(Command(GearIcon, "", "偏好设置   ·   场景导航、Rider、MCP", ShowPreferences));
        var export = Command(ExportPath, "构建设置", "构建设置和导出选项", Export);
        export.Background = Ink("454648"); export.Margin = new Thickness(0, 0, 4, 0);
        actions.Children.Add(export);
        layoutChoice.Click += (_, _) => LayoutPopup();
        layoutChoice.Width = 102; layoutChoice.Padding = new(7, 1);
        layoutChoice.Background = Ink("454648");
        Describe(layoutChoice, "切换工作区布局");
        actions.Children.Add(layoutChoice);
        foreach (var b in actions.Children.OfType<Button>()) b.Height = 22;

        var tabs = Row(0);
        sceneTab = Command(SceneIcon, "场景", "编辑场景", () => Tab(false));
        gameTab = Command(GameIcon, "游戏", "预览游戏相机", () => Tab(true));
        foreach (var tab in new[] { sceneTab, gameTab })
        {
            tab.Height = 25; tab.CornerRadius = default;
            tab.BorderThickness = new Thickness(0, 2, 0, 0);
            tab.Padding = new Thickness(9, 0, 9, 2);
        }
        FocusHeader(sceneTab, new(3));
        FocusHeader(gameTab, new(3));
        tabs.Children.Add(sceneTab); tabs.Children.Add(gameTab);
        var tools = Row(2); tools.HorizontalAlignment = HorizontalAlignment.Left;
        gridButton = Command(GridPath, "网格", "地面网格", () => { });
        gridButton.Click += (_, _) => { SetSceneGrid(!view.GridVisible); view.InvalidateVisual(); };
        var projection = Btn((view.Orthographic ? "正交" : "透视") + "   ▾", () => { });
        projection.Padding = new(8, 1); projection.Height = 21; projection.Background = Ink("484848");
        Describe(projection, "场景投影与标准视角");
        projection.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            foreach (var name in new[] { "透视", "正交", "顶视", "前视", "右视" })
            {
                var item = new MenuItem { Header = name }; item.Click += (_, _) =>
                {
                    view.Orthographic = name != "透视";
                    if (name is "顶视" or "前视" or "右视") { view.Pitch = name == "顶视" ? 1.569f : .08f; view.Yaw = name == "右视" ? MathF.PI / 2 : 0; }
                    UpdateNavigationHint();
                    projection.Content = (view.Orthographic ? "正交" : "透视") + "   ▾"; view.InvalidateVisual();
                }; menu.Items.Add(item);
            }
            menu.Open(projection);
        };
        tools.Children.Add(projection);
        tools.Children.Add(gridButton);
        tools.Children.Add(Command(FocusPath, "", "聚焦选择   F", view.FrameSelection));
        tools.Children.Add(Command(HomeIcon, "复位", "恢复场景相机默认视角", view.Reset));
        toolShortcut = SetTool;
        mainUI.CallbackError = dualUI.CallbackError = ex => Log(ex.GetBaseException().Message, LogLevel.Error, ex.ToString());
        var screen = new Grid { ClipToBounds = true }; screen.Children.Add(view); screen.Children.Add(mainUI); screen.Children.Add(view.Desk);
        overlay = Box(hud, "DE181C29", 10, 6); help = Box(hint, "DE181C29", 8, 6);
        foreach (var box in new[] { overlay, help })
        {
            box.Margin = new Thickness(14); box.HorizontalAlignment = HorizontalAlignment.Center;
            box.VerticalAlignment = box == overlay ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            box.IsHitTestVisible = false; screen.Children.Add(box);
        }
        BuildGeometryOverlay(screen);
        BuildRail(screen); SetTool("移动");
        var center = new Grid { RowDefinitions = new("25,26,*") };
        Put(center, Box(tabs, "2B2B2B", 0), 0);
        var sceneActions = Row(2); sceneActions.HorizontalAlignment = HorizontalAlignment.Right;
        BuildSceneToolbar(tools, sceneActions);
        sceneCommands = tools; sceneExtras = sceneActions;
        var sceneTools = Box(Columns("*,Auto", tools, sceneActions), "393939", 1);
        Put(center, WithGameTools(sceneTools, screen), 0, 1); Put(center, screen, 0, 2);
        var left = SplitVertical(Hierarchy(), consoleRows, "*,0,0");
        var middle = SplitVertical(center, liveGame, "*,0,0");
        Closing += (_, e) => { CommitInspectorEdit(); if (!closing && (saved != EditableScene || designer?.Dirty == true)) { e.Cancel = true; Dispatcher.UIThread.Post(async () => { if (await CanLeave()) { closing = true; Close(); } }); } };
        dock = new(this, left, middle, new ScrollViewer { Content = inspector }, Assets(), Path.Combine(Program.Root, "layout.json"));
        var root = new Grid { RowDefinitions = new("23,32,*,21") };
        transport.HorizontalAlignment = HorizontalAlignment.Center;
        menuHost.Child = MainMenu();
        Put(root, Columns("*,Auto", menuHost, extensionBar), 0);
        var bar = Box(Columns("*,Auto,*", brand, transport, actions), "242424", 0); bar.Padding = new Thickness(7, 0);
        Put(root, bar, 0, 1);
        Put(root, dock, 0, 2);
        Put(root, uiHost, 0, 2);
        Put(root, uiMenu, 0);
        uiHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
                actions.IsVisible = multiplayer.IsVisible = stateBadge.IsVisible = !Designing;
        };
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        Put(root, StatusBar(), 0, 3);
        Put(root, tutorial, 0, 2);
        Content = root; SetupDual(left, middle);
        try { ApplyLighting(BuildSettings.Load(project.Root).Lighting); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log("项目设置无法读取，临时使用默认光照。 " + e.Message, LogLevel.Warning);
        }
        Select([], false); Tab(false);
        Log(project.Name + "   ·   " + view.Adapter);
        KeyDown += KeyPressed; KeyUp += (_, e) => keys.Remove(e.Key); Deactivated += (_, _) => { keys.Clear(); view.CancelNavigation(); };
        timer.Tick += (_, _) => { try { Frame(); } catch (Exception e) { if (view.Game != null) Toggle(); Log(e.GetBaseException().Message, LogLevel.Error, e.ToString()); } };
        Opened += (_, _) =>
        {
            timer.Start();
            LoadPreferences();
            StartScripts();
            int opt = Array.IndexOf(Program.Args, "--scene-view");
            if (opt >= 0 && opt + 1 < Program.Args.Length &&
                Enum.TryParse<Maxy.Rendering.GeometryView>(Program.Args[opt + 1], true, out var mode) && Enum.IsDefined(mode))
            {
                Tab(false);
                if (view.Scene.Items.Length == 1)
                {
                    Select([0], false);
                    view.FrameSelection();
                    Select([], false);
                }
                SetDisplay(mode);
            }
            if (Program.Args.Contains("--ui-designer")) OpenUIDesigner();
            if (Program.Args.Contains("--verify")) Verify();
        };
        Closed += (_, _) => { StopMcp(); projectLease.Dispose(); StopScripts(); timer.Stop(); view.Game?.Dispose(); DisposeAssets(); second?.Dispose(); view.Dispose(); project.Dispose(); };
    }

    void Select(int[] indices, bool additive)
    {
        if (!additive) view.Selection.Clear();
        foreach (int i in indices) if ((uint)i < view.Scene.Items.Length && !view.Selection.Add(i) && additive) view.Selection.Remove(i);
        view.Selected = view.Selection.LastOrDefault(-1);
        Refresh();
    }
    void Refresh(bool rebuild = true)
    {
        Title = $"{(saved != EditableScene ? "* " : "")}{project.Name}   /   Maxy 0.3.9";
        SyncFileState();
        back.IsEnabled = undo.Count > 0; forward.IsEnabled = redo.Count > 0;
        back.Opacity = back.IsEnabled ? 1 : .36; forward.Opacity = forward.IsEnabled ? 1 : .36;
        if (rebuild) { Tree(); Inspect(); RefreshExtensionWindows(); }
        view.InvalidateVisual();
    }
    bool Locked()
    {
        if (view.Game == null) return false;
        Log("请先停止运行再编辑场景", LogLevel.Warning); return true;
    }
    void Edit(Document next)
    {
        if (view.Scene.Items.SequenceEqual(next.Items)) return;
        try { ApplyChange(next); }
        catch (Exception e) { Log(e.GetBaseException().Message, LogLevel.Warning); Refresh(); return; }
        if (numericStart != null)
        {
            view.Scene = next;
            UpdateGameView();
            Refresh(false);
            return;
        }
        undo.Push(CaptureEdit()); redo.Clear(); view.Scene = next;
        view.Selection.RemoveWhere(i => i >= next.Items.Length);
        if (view.Selected >= next.Items.Length) view.Selected = -1;
        Refresh();
    }
    EditState? numericStart;
    void BeginNumericEdit() => numericStart ??= CaptureEdit();
    void EndNumericEdit(bool cancel)
    {
        if (numericStart is not { } start) return;
        numericStart = null;
        if (cancel || view.Scene.Items.SequenceEqual(start.Scene.Items))
        {
            try { ApplyChange(start.Scene); view.Scene = start.Scene; }
            catch (Exception ex) { undo.Push(start); redo.Clear(); Log(ex.GetBaseException().Message, LogLevel.Error, ex.ToString()); }
        }
        else { undo.Push(start); redo.Clear(); }
        UpdateGameView();
        Refresh();
    }

    void ApplyChange(Document next)
    {
        if (view.Game is { } running) Playback.ApplyEdit(project.Module, running, view.Scene, next);
        else next.Validate();
    }

    void Restore(Stack<EditState> source, Stack<EditState> destination)
    {
        if (!source.TryPeek(out var doc)) return;
        try { ApplyChange(doc.Scene); }
        catch (Exception ex) { Log(ex.GetBaseException().Message, LogLevel.Error, ex.ToString()); return; }
        source.Pop();
        destination.Push(CaptureEdit()); view.Scene = doc.Scene;
        Select(doc.Selected.Select(id => Array.FindIndex(view.Scene.Items, n => n.Id == id)).ToArray(), false);
    }
    void Add(Prefab p)
    {
        if (Locked()) return;
        var items = view.Scene.Items;
        if (p.Unique && items.Any(n => n.Kind == p.Kind)) { Log(p.Title + " 只能有一个", LogLevel.Warning); return; }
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
            X = n.Parent is Guid ancestor && ids.ContainsKey(ancestor) ? n.X : n.X + 1,
            Parameters = new(n.Parameters),
            DisabledComponents = new(n.DisabledComponents),
            TypedComponents = n.CopyTypedComponents(),
            Components = n.Components.ToDictionary(pair => pair.Key, pair => new Dictionary<string, float>(pair.Value)),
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
        CommitInspectorEdit();
        if (view.Game != null) { Log("试玩修改仅临时生效，停止后可保存编辑场景。", LogLevel.Warning); return false; }
        try
        {
            project.Module.Validate(view.Scene);
            Playback.ValidateComponents(project.Module, view.Scene);
            view.Scene.Save(project.ScenePath); saved = view.Scene; Refresh(); Log("场景已保存   ·   " + project.ScenePath); return true;
        }
        catch (Exception e) { Log(e.Message, LogLevel.Error, e.ToString()); return false; }
    }
    void Export() => ShowSettings(true);
    void ExportNow()
    {
        if (Locked()) return;
        try
        {
            if (compiler != null && (failed || compiling || scriptsPending || reloadNeeded))
            {
                Log("请先完成脚本更新并解决编译错误，再构建项目。", LogLevel.Warning);
                return;
            }
            var file = ProjectFiles.Export(project, view.Scene, Program.Root);
            Log("已导出   ·   " + file);
            Process.Start(new ProcessStartInfo(Path.GetDirectoryName(file)!) { UseShellExecute = true });
        }
        catch (Exception e) { Log(e.Message, LogLevel.Error, e.ToString()); }
    }
    async Task<bool> CanLeave()
    {
        CommitInspectorEdit();
        if (designer != null && !await designer.CanLeave()) return false;
        if (view.Game != null) ToggleSession();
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
                if (selection.FirstOrDefault()?.TryGetLocalPath() is string path &&
                    await CreateFromTemplate(this, path) is string manifest) Switch(manifest);
            }
            else
            {
                var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "仅打开可信项目，项目会执行 C# 代码", FileTypeFilter = [new FilePickerFileType("Maxy") { Patterns = ["*.maxy"] }] });
                if (files.FirstOrDefault()?.TryGetLocalPath() is string file) Switch(file);
            }
        }
        catch (Exception e) { Log(e.Message, LogLevel.Error, e.ToString()); }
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
            if (!Program.Args.Contains("--verify")) Program.Remember(opened.Manifest);
            if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime life) life.MainWindow = next;
            closing = true; Close();
        }
        catch (Exception e)
        {
            if (Program.Args.Contains("--verify")) { File.WriteAllText(Path.Combine(Program.Root, "verify-error.log"), e.ToString()); Environment.Exit(2); }
            Log(e.GetBaseException().Message, LogLevel.Error, e.ToString());
        }
    }
    void Tab(bool game)
    {
        keys.Clear();
        game = game && !dock.Dual; view.GameTab = game;
        if (game) CloseScenePopup();
        ShowGameTools(game);
        UpdateGeometryOverlay();
        sceneCommands.IsEnabled = sceneExtras.IsEnabled = !game; sceneCommands.Opacity = sceneExtras.Opacity = game ? .45 : 1;
        gameTab.Background = game ? Ink(PanelColor) : Brushes.Transparent;
        sceneTab.Background = !game ? Ink(PanelColor) : Brushes.Transparent;
        navigation.IsVisible = palette.IsVisible = !game;
        tutorial.IsVisible = false;
        overlay.IsVisible = help.IsVisible = game && showGameHud && view.Game != null;
        view.Focus(); view.InvalidateVisual();
    }
    void Toggle()
    {
        CommitInspectorEdit();
        if (view.Game == null && designer != null && !designer.ReadyToPlay())
        {
            SetDesigning(true);
            return;
        }
        if (view.Game == null && compiler != null) { RequestScripts(true); return; }
        ToggleSession();
        if (scriptsPending) RequestScripts(false);
    }
    void ToggleSession()
    {
        if (view.Game == null)
        {
            try
            {
                if (designer != null && !designer.ReadyToPlay()) { SetDesigning(true); return; }
                if (clearOnPlay) ClearConsole();
                pauseRequested = false;
                var session = Playback.Start(project.Module, view.Scene, OnScriptLog);
                try { sessionUI = new SessionUI(project.Root, Playback.VisualState(view.Scene, session).Game!); }
                catch { session.Dispose(); throw; }
                view.Game = session;
                beforePlay = view.Scene;
                playUndo.Clear(); playRedo.Clear();
                view.Time = delay = 0; last = clock.Elapsed.TotalSeconds;
                Transport();
                returnToUI = Designing;
                if (returnToUI) SetDesigning(false);
                Log("试玩中   ·   可调整检查器，停止后还原   ·   Ctrl+P 停止"); Tab(true);
                FocusGameOnPlay();
            }
            catch (Exception e) { Log(e.GetBaseException().Message, LogLevel.Error, e.ToString()); return; }
        }
        else
        {
            try { view.Game.Dispose(); } catch (Exception ex) { Log(ex.GetBaseException().Message, LogLevel.Error, ex.ToString()); }
            if (automaticMaximize) dock.RestoreMaximized();
            sessionUI = null;
            view.Game = null; keys.Clear(); view.ReleaseSession(); second?.ReleaseSession();
            view.Scene = beforePlay!; beforePlay = null; drag = null;
            playUndo.Clear(); playRedo.Clear();
            paused = false; Transport();
            Tab(false); Log("已停止   ·   场景已恢复");
            if (returnToUI) { returnToUI = false; SetDesigning(true); }
        }
        UpdateGameView(); Refresh();
        if (view.Game != null && dock.Dual) second?.Focus();
        if (stepRequested && view.Game != null) { stepRequested = false; OneStep(); }
    }
    void Pause()
    {
        if (view.Game == null) return;
        paused = !paused; Transport(); keys.Clear();
        if (!paused && dock.Dual && second != null) second.Focus();
        else view.Focus();
    }
    void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (e.Handled || view.IsFlying || drag != null || numericStart != null) return;
        var mods = e.KeyModifiers;
        const KeyModifiers ctrl = KeyModifiers.Control;
        if (Designing)
        {
            if (e.Key == Key.F5 || (e.Key == Key.P && mods == ctrl)) { Toggle(); e.Handled = true; }
            else designer!.Keys(sender, e);
            return;
        }
        if (!view.GameTab && mods == KeyModifiers.Shift && e.Key == Key.G && e.Source is not TextBox && !view.IsFlying)
        {
            ToggleSheet(SceneSheet.Display);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.C && mods == (ctrl | KeyModifiers.Shift)) { OpenConsole(); e.Handled = true; return; }
        if (e.Key == Key.F1) { Guide(!tutorial.IsVisible); e.Handled = true; return; }
        if (e.Key == Key.Escape && tutorial.IsVisible) { Guide(false); e.Handled = true; return; }
        if (e.Key == Key.F5 || (e.Key == Key.P && mods == ctrl)) { Toggle(); e.Handled = true; return; }
        if (e.Key == Key.S && mods == ctrl) { Save(); e.Handled = true; return; }
        if (e.Key == Key.P && mods == (ctrl | KeyModifiers.Shift)) { CommitInspectorEdit(); Pause(); e.Handled = true; return; }
        if (e.Key == Key.P && mods == (ctrl | KeyModifiers.Alt)) { CommitInspectorEdit(); OneStep(); e.Handled = true; return; }
        if (e.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox) return;
        if (AssetBrowserFocused || e.Source is ListBoxItem or ListBox) return;
        if (mods == ctrl && e.Key == Key.Z) Restore(undo, redo);
        else if ((mods == ctrl && e.Key == Key.Y) || (mods == (ctrl | KeyModifiers.Shift) && e.Key == Key.Z)) Restore(redo, undo);
        else if (mods == KeyModifiers.None && e.Key == Key.F2 && !view.GameTab && view.Game == null) RenameSelection();
        else if (mods == ctrl && e.Key == Key.D) Duplicate();
        else if (mods == ctrl && e.Key == Key.F) { search.Focus(); search.SelectAll(); }
        else if (mods != KeyModifiers.None) return;
        else if (view.Game != null && e.Key == Key.Escape) Toggle();
        else if (view.Game != null && e.Key == Key.Space) Pause();
        else if (view.Game != null && (view.GameTab || (dock.Dual && !view.IsFocused)))
        {
            if (!keys.Add(e.Key)) return;
            if (e.Key == Key.R) { Toggle(); Toggle(); }
        }
        else if (e.Key == Key.Delete) Delete();
        else if (e.Key == Key.F) view.FrameSelection();
        else if (e.Key == Key.Q) toolShortcut("平移");
        else if (e.Key == Key.W) toolShortcut("移动");
        else if (e.Key == Key.E) toolShortcut("旋转");
        else if (e.Key == Key.R) toolShortcut("缩放");
        else return;
        e.Handled = true;
    }
    void Frame()
    {
        if (FocusManager?.GetFocusedElement() is TextBox || view.IsFlying || (dock.Dual && view.IsFocused) || activeInspectorField != null) keys.Clear();
        var now = clock.Elapsed.TotalSeconds;
        if (logPending && now >= nextConsolePaint) { nextConsolePaint = now + .08; RefreshConsole(); }
        if (view.Game is { } session)
        {
            if (!paused && session.Result == null)
            {
                delay += Math.Min(now - last, .1);
                int KeyState(Key a, Key b) => !view.IsFlying && (keys.Contains(a) || keys.Contains(b)) ? 1 : 0;
                var input = new Vector2(KeyState(Key.D, Key.Right) - KeyState(Key.A, Key.Left), KeyState(Key.S, Key.Down) - KeyState(Key.W, Key.Up));
                if (input.LengthSquared() > 1) input = Vector2.Normalize(input);
                while (delay >= 1d / 60 && session.Result == null && !pauseRequested)
                {
                    Simulate(session, input); delay -= 1d / 60;
                }
                view.InvalidateVisual();
            }
            if (pauseRequested)
            {
                pauseRequested = false;
                delay = 0;
                if (!paused) Pause();
            }
            if (showGameHud)
            {
                hud.Text = session.Hud;
                hint.Text = paused ? "已暂停   /   空格继续" : session.Result is { } result ? result + "   /   R 重开" : session.Hint;
            }
        }
        UpdateGameView(); last = now;
        UpdateGeometryOverlay();
        view.RefineFrame();
        second?.RefineFrame();
        UpdateBodyInspector();
        if (previousSample > 0) SampleProfiler((now - previousSample) * 1000, simulationCpu, simulationSteps);
        previousSample = now;
        simulationCpu = 0;
        simulationSteps = 0;
        if (now > nextStats)
        {
            stats.Text = $"{view.PixelWidth} × {view.PixelHeight}     {view.SubmittedTriangles:N0} tris     {(view.Cached ? "缓存" : view.FrameMilliseconds.ToString("F2") + " ms")}  ";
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
                CheckAlignment(this, name);
                bmp.Render(this); bmp.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
            }
            if (Program.Args.Contains("--verify-network"))
            {
                await Task.Delay(300);
                Shot("network-toolbar");
                await VerifyNetworkInspector(Shot, dir);
                await MultiplayerDialog(dir);
                File.WriteAllText(Path.Combine(dir, "network-verified.txt"), "PASS multiplayer dialog, connected peers, client reports and cleanup");
                closing = true;
                Close();
                return;
            }
            if (Program.Args.Contains("--verify-geometry-view"))
            {
                await VerifyGeometryView(Shot, dir);
                closing = true;
                Close();
                return;
            }
            if (Program.Args.Contains("--verify-game-ui"))
            {
                await VerifyProjectUI(Shot);
                closing = true;
                Close();
                return;
            }
            if (Program.Args.Contains("--verify-scripted"))
            {
                await VerifyScripted(Shot);
                closing = true;
                Close();
                return;
            }
            await Task.Delay(800); Shot("editor");
            if (Program.Args.Contains("--inspect"))
            {
                view.VerifyNavigation();
                await VerifyContextMenus(Shot);
                await VerifyObjectIcons(Shot);
                view.VerifyMeshSnap(name => { UpdateGameView(); Shot(name); });
                view.VerifyOutline();
                await VerifyToolbarSizing(Shot);
                await VerifyAssetBrowser(Shot);
                await VerifyControlTheme(Shot);
                await VerifySceneToolbar(Shot);
                await VerifyGizmos(Shot);
                await VerifyPreferences(dir);
                await VerifySettings(dir);
                await VerifyInspector(Shot);
                await VerifyLiveEdits(Shot);
                await VerifyGameTools(Shot);
            }
            if (Program.Args.Contains("--layouts"))
            {
                dock.SetDual(true); await Task.Delay(600); Shot("dual");
                if (project.ModuleName == "Sandbox")
                {
                    var original = view.Lighting;
                    var camera = (view.Target, view.Pitch, view.Yaw, view.Distance, view.Orthographic);
                    try
                    {
                        // Keep the horizon and solar disc in view; the game camera retains its overhead angle.
                        (view.Target, view.Pitch, view.Yaw, view.Distance, view.Orthographic) =
                            (new Vector3(0, 1.45f, 0), .09f, .32f, 11.5f, false);
                        view.InvalidateVisual();
                        var standard = new Maxy.Rendering.LightingSettings();
                        var gi = standard with { RealtimeGI = true };
                        var sunset = gi with { SkyPreset = 1, SunElevation = 10, SunAzimuth = 218 };
                        var reflected = gi with { Reflections = true };
                        foreach (var (name, lighting) in new[]
                        {
                            ("lighting-basic", standard), ("lighting-gi", gi),
                            ("lighting-software", reflected), ("lighting-ray", reflected with { HardwareRayTracing = true }),
                            ("geometry-stats", standard with { VirtualGeometry = true, GeometryError = 0, GeometryPages = 256 }),
                            ("geometry-lit", reflected with { VirtualGeometry = true, GeometryPages = 8 }),
                            ("lighting-sunset", sunset)
                        })
                        {
                            var game = second ?? throw new Exception("Missing game preview");
                            long a = view.RenderedFrames, b = game.RenderedFrames;
                            bool changed = view.Lighting != lighting;
                            ApplyLighting(lighting);
                            await Task.Delay(160);
                            if (lighting.RealtimeGI && view.SupportsRealtimeGI)
                            {
                                for (int i = 0; i < 30 && (view.ScreenHistoryLength < 3 || game.ScreenHistoryLength < 3); ++i)
                                    await Task.Delay(40);
                                if (view.ScreenHistoryLength < 3 || game.ScreenHistoryLength < 3)
                                    throw new Exception("Screen GI failed to converge in both views");
                            }
                            if (lighting.VirtualGeometry)
                            {
                                for (int i = 0; i < 90 && (view.GeometryPending || game.GeometryPending); ++i)
                                    await Task.Delay(40);
                                if (view.GeometryPending || game.GeometryPending)
                                    throw new Exception("Geometry streaming did not settle: " + name);
                            }
                            foreach (var viewport in new[] { view, game })
                            {
                                bool active = lighting.VirtualGeometry && viewport.SupportsVirtualGeometry;
                                var stats = viewport.Geometry;
                                if (stats.Active != active || active && (stats.Visible <= 0 || stats.Visible > stats.Meshlets ||
                                    stats.Triangles <= 0 || stats.Triangles > viewport.TriangleCount || stats.DrawCalls <= 0 ||
                                    stats.ResidentBytes <= 0 || stats.ResidentPages > lighting.GeometryPages))
                                    throw new Exception($"Unexpected geometry in {(viewport.GameTab ? "game" : "scene")} view: {name}, {stats}");
                                bool hardware = lighting.Reflections && lighting.HardwareRayTracing && viewport.SupportsRayQuery;
                                if (viewport.ReflectionsActive != lighting.Reflections || viewport.UsingHardwareRayTracing != hardware)
                                    throw new Exception($"Unexpected reflection path in {(viewport.GameTab ? "game" : "scene")} view: {name}");
                            }
                            if (lighting.VirtualGeometry)
                            {
                                var old = (showPerformance, showGameHud);
                                try
                                {
                                    showPerformance = true;
                                    showGameHud = false;
                                    SyncGameControls(true);
                                    await Task.Delay(80);
                                    Shot(name);
                                }
                                finally
                                {
                                    (showPerformance, showGameHud) = old;
                                    SyncGameControls(true);
                                }
                            }
                            else Shot(name);
                            if (view.Lighting != lighting || game.Lighting != lighting ||
                                changed && (view.RenderedFrames <= a || game.RenderedFrames <= b))
                                throw new Exception("Lighting failed to refresh both views: " + name);
                        }
                    }
                    finally
                    {
                        (view.Target, view.Pitch, view.Yaw, view.Distance, view.Orthographic) = camera;
                        ApplyLighting(original);
                        view.InvalidateVisual();
                    }
                }
                await dock.VerifyDocking(Shot);
                await VerifyPanelFocus(Shot);
                await VerifySyncedViews(Shot);
                double before = view.Time; OneStep();
                if (!paused || view.Time <= before || second?.Game != view.Game) throw new Exception("Dual playback failed");
                await Task.Delay(150); Shot("step"); Toggle(); dock.SetDual(false); await Task.Delay(300);
                view.Orthographic = true; view.InvalidateVisual(); await Task.Delay(250); Shot("ortho"); view.Orthographic = false; view.InvalidateVisual();
            }
            Guide(true); await Task.Delay(170); Shot("guide"); Guide(false);
            var p = project.Module.Prefabs.First(x => !x.Unique);
            Add(p); Delete(); Restore(undo, redo); Restore(undo, redo);
            if (view.Scene != saved) throw new Exception("Undo failed");
            if (saved.Items.Length > 1) { Select([0, 1], false); view.Yaw = -.5f; view.GridVisible = true; view.InvalidateVisual(); await Task.Delay(220); Shot("selection"); }
            Toggle();
            if (view.Game == null) throw new Exception(status.Text);
            keys.Add(Key.W); await Task.Delay(900); Pause(); Pause(); Shot("game"); Toggle();
            Toggle(); if (view.Game == null) throw new Exception(status.Text); Toggle();
            var build = Program.Args.Contains("--export-test") ? ProjectFiles.Export(project, saved, Program.Root) : "editor verified";
            File.WriteAllText(Path.Combine(dir, "verified.txt"), build);
            if (Program.VerifyQueue.TryDequeue(out var next)) { Switch(next); return; }
            closing = true; Close();
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(Program.Root, "verify-error.log"), e.ToString()); Environment.Exit(2); }
    }
}
