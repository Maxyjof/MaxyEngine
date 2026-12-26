using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    SessionUI? sessionUI;
    readonly Maxy.Presentation.GameCanvas mainUI = new() { ClipToBounds = true, IsVisible = false };
    readonly Maxy.Presentation.GameCanvas dualUI = new() { ClipToBounds = true, IsVisible = false };

    void PresentUI(Maxy.Presentation.GameCanvas canvas, Viewport? viewport, GameUI.Root? root)
    {
        canvas.ProjectRoot = project.Root;
        canvas.Bind(viewport == null ? null : root);
        canvas.IsVisible = viewport != null && root != null;
        if (viewport == null || root == null) return;
        var bounds = viewport.GameImageBounds(viewport.GameRenderSize);
        canvas.Margin = new Thickness(bounds.Left, bounds.Top, viewport.Bounds.Width - bounds.Right, viewport.Bounds.Height - bounds.Bottom);
        canvas.Refresh();
        viewport.ProjectMarkers(canvas);
    }

    readonly Grid consoleRows = new() { RowDefinitions = new("25,*") };
    readonly Grid liveGame = new() { RowDefinitions = new("26,*") };
    readonly TextBlock previewHud = Label("", White, 12, true);
    readonly Button layoutChoice = Btn("布局  ▾", () => { });
    Viewport? second;
    Button advance = null!;
    void OneStep()
    {
        if (view.Game == null) { stepRequested = true; Toggle(); if (!compiling) stepRequested = false; return; }
        if (!paused) Pause();
        if (view.Game.Result == null) { Simulate(view.Game, default); view.InvalidateVisual(); second?.InvalidateVisual(); }
    }
    void LayoutPopup()
    {
        var menu = new ContextMenu();
        foreach (var (label, dual) in new[] { ("默认布局", false), ("双视图布局", true) })
        {
            var item = new MenuItem { Header = label }; item.Click += (_, _) => dock.SetDual(dual); menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var max = new MenuItem { Header = dock.Maximized < 0 ? "最大化当前面板    Shift+Space" : "还原视图    Shift+Space" };
        max.Click += (_, _) => MaximizePanel(activePanel);
        menu.Items.Add(max);
        var onPlay = new MenuItem { Header = (maximizeOnPlay ? "✓  " : "") + "运行时最大化游戏" };
        onPlay.Click += (_, _) => maximizeOnPlay = !maximizeOnPlay;
        menu.Items.Add(onPlay);
        menu.Open(layoutChoice);
    }
    Control MainMenu()
    {
        var menu = new Menu { Background = Ink("303030"), FontSize = 12 };
        void Group(string name, params (string title, Action run)[] entries)
        {
            var head = new MenuItem { Header = name, Padding = new Thickness(8, 1), FontSize = 12 };
            foreach (var entry in entries)
            {
                var item = new MenuItem { Header = entry.title, FontSize = 12 };
                item.Click += (_, _) => entry.run(); head.Items.Add(item);
            }
            menu.Items.Add(head);
        }
        Group("文件", ("项目管理…", ShowWelcome), ("新建项目…", () => Pick(true)), ("打开项目…", () => Pick(false)), ("保存场景      Ctrl+S", () => Save()), ("构建设置…", Export), ("退出", () => Close()));
        Group("编辑", ("撤销      Ctrl+Z", () => Restore(undo, redo)), ("重做      Ctrl+Y", () => Restore(redo, undo)), ("复制      Ctrl+D", Duplicate), ("删除      Delete", Delete), ("运行 / 停止      Ctrl+P", Toggle), ("暂停 / 继续      Ctrl+Shift+P", Pause), ("单帧步进      Ctrl+Alt+P", OneStep), ("偏好设置…", ShowPreferences), ("项目设置…", () => ShowSettings()));
        if (HasCodeProject)
            Group("脚本", ("在 Rider 中打开项目", OpenRider), ("新建 C# 组件…", CreateBehaviour), ("检查并重新加载", () => RequestScripts(false)));
        Group("资源", ("另存为预制体…", SavePrefab), ("实例化预制体…", PickPrefab), ("打开项目目录", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(project.Root) { UseShellExecute = true })));
        Group("游戏对象", project.Module.Prefabs.Select(p => (p.Title, (Action)(() => Add(p)))).ToArray());
        var components = Playback.Catalog(project.Module);
        if (components.Count > 0) Group("组件", components.Select(pair => (Playback.Title(project.Module, pair.Key), (Action)(() =>
        {
            if (Locked()) return;
            var i = view.Selected;
            if (i < 0 || view.Selection.Count != 1) { Log("请只选择一个对象", LogLevel.Warning); return; }
            var n = view.Scene.Items[i];
            if (!project.Module.Prefabs.First(p => p.Kind == n.Kind).Scriptable || n.Components.ContainsKey(pair.Key)) { Log("此对象不可添加该组件", LogLevel.Warning); return; }
            var nodes = view.Scene.Items.ToArray();
            nodes[i] = n with { Components = new(n.Components) { [pair.Key] = new(pair.Value) } };
            Edit(view.Scene with { Items = nodes });
        }))).ToArray());
        Group("窗口", ("包管理器…", OpenPackages), ("UI 设计器", OpenUIDesigner), ("游戏 UI 控件…", OpenUIShowcase), ("场景", () => ShowView(false)), ("游戏", () => ShowView(true)),
            ("层级", () => dock.ShowPane(0)), ("检查器", () => dock.ShowPane(1)),
            ("项目", () => { dock.ShowPane(2); showProjectTab?.Invoke(); }),
            ("最大化 / 还原      Shift+Space", () => MaximizePanel(activePanel)),
            ("控制台      Ctrl+Shift+C", OpenConsole), ("默认布局", () => dock.SetDual(false)), ("双视图布局", () => dock.SetDual(true)), ("聚焦选中对象      F", view.FrameSelection), ("重置视角", view.Reset), ("性能分析器   Profiler", ShowProfiler), ("运行时检查器…", OpenLiveStudio));
        if (Program.Args.Contains("--verify-live")) { Opened -= OnVerifyLive; Opened += OnVerifyLive; }
        AddExtensionMenu(menu);
        Group("帮助", ("快速入门      F1", () => Guide(true)));
        return menu;
    }

    static Grid SplitVertical(Control upper, Control lower, string rows)
    {
        var grid = new Grid { RowDefinitions = new(rows) };
        Put(grid, upper, 0); Put(grid, lower, 0, 2);
        Put(grid, new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = Ink("202020")
        }, 0, 1);
        return grid;
    }
    void SetupDual(Grid left, Grid center)
    {
        var header = Caption(ConsoleIcon, "控制台", White, 14);
        header.Margin = new(7, 0);
        FocusHeader(header, new(0, true));
        var expand = Command(ExpandConsoleIcon, "", "独立控制台   Ctrl+Shift+C", OpenConsole);
        expand.Background = Brushes.Transparent;
        Put(consoleRows, Box(Columns("*,Auto", header, expand), Inset, 0), 0);
        Put(consoleRows, BuildConsole(), 0, 1);
        var dualScreen = new Grid { ClipToBounds = true };
        var host = new Grid { ClipToBounds = true };
        dualScreen.Children.Add(host);
        Put(liveGame, GameToolbar(true, dualScreen), 0);
        Put(liveGame, dualScreen, 0, 1);
        var badge = Box(previewHud, "CD202020", 5, 2);
        dualBadge = badge; badge.IsHitTestVisible = false;
        badge.HorizontalAlignment = HorizontalAlignment.Center; badge.VerticalAlignment = VerticalAlignment.Top; badge.Margin = new Thickness(7);
        void Change(bool dual)
        {
            foreach (var grid in new[] { left, center })
            {
                grid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
                grid.RowDefinitions[1].Height = new GridLength(dual ? 3 : 0);
                grid.RowDefinitions[2].Height = new GridLength(dual ? Math.Clamp(grid == left ? dock.LogRatio : dock.SceneRatio, .15, 5) : 0, GridUnitType.Star);
                grid.RowDefinitions[0].MinHeight = dual ? 150 : 0;
                grid.RowDefinitions[2].MinHeight = dual ? 100 : 0;
            }
            consoleRows.IsVisible = liveGame.IsVisible = dual;
            layoutChoice.Content = dual ? "双视图布局   ▾" : "默认布局   ▾";
            gameTab.IsVisible = !dual;
            host.Children.Clear(); second?.Dispose(); second = null;
            if (dual)
            {
                second = new Viewport(project.Module) { Lighting = view.Lighting, FrameData = view.FrameData, GameTab = true, Scene = view.Scene, Game = view.Game };
                second.BindGameInput(z => { outputZoom = z; view.SetOutput(outputFormat, z); SyncGameControls(true); });
                second.SetOutput(outputFormat, outputZoom);
                host.Children.Add(second); host.Children.Add(dualUI); host.Children.Add(second.Desk); host.Children.Add(badge);

            }
            arrangeAssetTabs?.Invoke(dual);
            RefreshConsole();
            Tab(view.Game != null && !dual);
        }
        InstallPanelFocus(left, center);
        dock.DualChanged = Change; Change(dock.Dual);
    }
    void UpdateGameView()
    {
        SyncGameControls();
        var ui = sessionUI?.Current;
        view.UpdateSurface(project.Root);
        PresentUI(mainUI, view.GameTab ? view : null, ui);

        view.GamePreviewAspect = second?.PreviewAspect ?? 0;
        if (second == null) { PresentUI(dualUI, null, null); return; }
        if (second.Scene != view.Scene || second.Game != view.Game || second.Time != view.Time)
        {
            second.Scene = view.Scene; second.Game = view.Game; second.Time = view.Time; second.InvalidateVisual();
        }
        second.UpdateSurface(project.Root);
        PresentUI(dualUI, second, ui);
        previewHud.Text = view.Game == null ? "游戏预览   ·   F5 运行" : paused ? "已暂停   ·   空格继续" : view.Game.Result ?? view.Game.Hud;
    }
}
