using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Maxy.Studio;

/// <summary>One viewport anchor, four docking edges and independently owned tool windows.</summary>
sealed class DockWorkspace : UserControl
{
    enum Edge { Left, Right, Bottom, Top }
    sealed class Placement
    {
        public Edge Side { get; set; }
        public bool Floating { get; set; }
        public int? X { get; set; }
        public int? Y { get; set; }
        public double Width { get; set; } = 380;
        public double Height { get; set; } = 560;
    }
    sealed class Layout
    {
        public bool Dual { get; set; }
        public double BrowserWidth { get; set; } = 245;
        public double SceneRatio { get; set; } = 1;
        public double LogRatio { get; set; } = .49;
        public Placement[] Panes { get; set; } =
        [
            new() { Side = Edge.Left },
            new() { Side = Edge.Right },
            new() { Side = Edge.Bottom, Width = 810, Height = 320 }
        ];
        public double[] Sizes { get; set; } = [246, 324, 230, 180];
    }

    static readonly string[] Names = ["层级", "检查器", "项目与控制台"];
    static readonly string[] Sides = ["左侧", "右侧", "底部", "顶部"];
    static readonly IBrush Surface = Brush.Parse("#383838");
    static readonly IBrush Accent = Brush.Parse("#83B5ED");
    static readonly IBrush Muted = Brush.Parse("#999999");
    static readonly IBrush Seam = Brush.Parse("#202020");
    readonly Grid grid = new() { ColumnDefinitions = new("0,0,*,0,0"), RowDefinitions = new("0,0,*,0,0") };
    readonly Control[] tools = new Control[3];
    readonly Button[] floatButtons = new Button[3];
    readonly Window?[] windows = new Window?[3];
    readonly GridSplitter[] splitters = new GridSplitter[4];
    readonly Window owner;
    readonly string layoutFile;
    readonly Border target = new()
    {
        IsVisible = false,
        IsHitTestVisible = false,
        CornerRadius = new(2),
        BorderBrush = Accent,
        Background = Brush.Parse("#42548DD4"),
        BorderThickness = new(2)
    };
    readonly TextBlock dropHint = new()
    {
        Foreground = Brushes.White,
        FontWeight = FontWeight.Normal,
        FontSize = 12,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
    Layout state;
    bool attached, closing;
    readonly Grid centerFrame = new() { ColumnDefinitions = new("*,0,0") };
    readonly GridSplitter projectSplit = new() { Background = Seam, ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    public Action<bool>? DualChanged;
    public bool Dual => state.Dual;
    public Action? StoreRatios;
    public double SceneRatio { get => state.SceneRatio; set => state.SceneRatio = value; }
    public double LogRatio { get => state.LogRatio; set => state.LogRatio = value; }
    public void SetDual(bool enabled)
    {
        foreach (var i in Enumerable.Range(0, windows.Length)) ReleaseWindow(i);
        state = new Layout { Dual = enabled };
        if (enabled) state.Sizes = [262, 324, 230, 180];
        Apply(); DualChanged?.Invoke(enabled); SaveLayout();
    }

    public DockWorkspace(Window owner, Control hierarchy, Control center, Control inspector, Control assets, string layoutFile)
    {
        this.owner = owner;
        this.layoutFile = layoutFile;
        state = ReadLayout();
        ClipToBounds = true;
        Background = Seam;
        grid.ColumnDefinitions[2].MinWidth = 365;
        grid.RowDefinitions[2].MinHeight = 235;
        centerFrame.Children.Add(center); Grid.SetColumn(projectSplit, 1); centerFrame.Children.Add(projectSplit); Put(centerFrame, 2, 2);
        projectSplit.PointerEntered += (_, _) => projectSplit.Background = Accent;
        projectSplit.PointerExited += (_, _) => projectSplit.Background = Seam;
        projectSplit.DragCompleted += (_, _) => Dispatcher.UIThread.Post(SaveLayout);
        tools[0] = Pane(0, hierarchy);
        tools[1] = Pane(1, inspector);
        tools[2] = Pane(2, assets);
        foreach (var edge in Enum.GetValues<Edge>())
        {
            bool column = edge is Edge.Left or Edge.Right;
            var split = new GridSplitter
            {
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                ResizeDirection = column ? GridResizeDirection.Columns : GridResizeDirection.Rows,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Seam,
                Focusable = false,
                ShowsPreview = true
            };
            split.PointerEntered += (_, _) => split.Background = Accent;
            split.PointerExited += (_, _) => split.Background = Seam;
            split.DragCompleted += (_, _) => Dispatcher.UIThread.Post(SaveLayout);
            splitters[(int)edge] = split;
            if (column) Put(split, edge == Edge.Left ? 1 : 3, 0, 5);
            else Put(split, 2, edge == Edge.Top ? 1 : 3);
        }
        target.Child = new Border
        {
            Background = Brush.Parse("#DE253552"),
            CornerRadius = new(4),
            Child = dropHint,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new(14, 9)
        };
        Content = new Grid { Children = { grid, target } };
        Apply();
        SizeChanged += (_, _) => Limits();
        centerFrame.SizeChanged += (_, _) => LimitProjectWidth();
        AttachedToVisualTree += (_, _) =>
        {
            attached = true;
            closing = false;
            owner.Closing += Closing;
            owner.Opened += OpenFloats;
            if (owner.IsVisible) Dispatcher.UIThread.Post(() => OpenFloats(null, EventArgs.Empty));
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (!closing) SaveLayout();
            attached = false;
            owner.Closing -= Closing;
            owner.Opened -= OpenFloats;
            for (int i = 0; i < windows.Length; i++) ReleaseWindow(i);
        };
    }

    void Put(Control c, int col, int row, int span = 1)
    {
        Grid.SetColumn(c, col);
        Grid.SetRow(c, row);
        Grid.SetRowSpan(c, span);
        if (!grid.Children.Contains(c)) grid.Children.Add(c);
    }

    Control Pane(int id, Control child)
    {
        bool shelf = id == 2;
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var dots = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M1 1h2M6 1h2M1 6h2M6 6h2M1 11h2M6 11h2"),
            StrokeThickness = 1.6,
            Stroke = Muted,
            Width = 10,
            Height = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!shelf) title.Children.Add(Studio.VectorIcon(id == 0
            ? "M2 1H8V6H2Z M5 6V16H10 M5 10H10 M10 8H16V12H10Z M10 14H16V18H10Z"
            : "M1 4H5 M9 4H17 M5 2H9V6H5Z M1 10H11 M15 10H17 M11 8H15V12H11Z M1 16H5 M9 16H17 M5 14H9V18H5Z",
            "C8C8C8", 13));
        if (!shelf) title.Children.Add(new TextBlock
        {
            Text = Names[id],
            Foreground = Brush.Parse("#DDDDDD"),
            FontWeight = FontWeight.Normal,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        });
        var grip = new Border
        {
            Background = Surface,
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.SizeAll),
            BorderBrush = Brush.Parse("#6D7279"),
            BorderThickness = shelf ? default : new(0, 2, 0, 0),
            Padding = new(9, 0, 11, 2),
            Child = title
        };
        title.VerticalAlignment = VerticalAlignment.Center;
        if (!shelf)
        {
            var tabLine = grip.BorderBrush;
            child.GotFocus += (_, _) => grip.BorderBrush = Accent;
            child.LostFocus += (_, _) => grip.BorderBrush = tabLine;
        }
        const string dragTip = "拖到边缘停靠或交换面板，拖到中间浮动。右键选择位置。";
        if (!shelf)
        {
            ToolTip.SetTip(grip, dragTip);
            BindDrag(grip, id);
        }

        var toggle = floatButtons[id] = new Button
        {
            Width = 22,
            Height = 21,
            Padding = default,
            Background = Brushes.Transparent,
            BorderThickness = default,
            CornerRadius = new(2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = false,
            Foreground = Muted,
            FontSize = 15,
            Margin = new(0, 0, 2, 0)
        };
        toggle.Click += (_, _) => Move(id, state.Panes[id].Floating ? state.Panes[id].Side : null);
        var menu = new ContextMenu();
        foreach (var e in Enum.GetValues<Edge>())
        {
            var item = new MenuItem { Header = "停靠至" + Sides[(int)e] };
            item.Click += (_, _) => Move(id, e);
            menu.Items.Add(item);
        }
        var pop = new MenuItem { Header = "浮动窗口" };
        pop.Click += (_, _) => Move(id, null);
        menu.Items.Add(pop);
        var reset = new MenuItem { Header = "重置全部布局" };
        reset.Click += (_, _) => ResetLayout();
        menu.Items.Add(reset);
        var drag = new Border
        {
            Child = dots, Background = Brushes.Transparent, Cursor = grip.Cursor, Width = 22
        };
        ToolTip.SetTip(drag, dragTip);
        BindDrag(drag, id);
        var chrome = new DockPanel { Background = Brush.Parse("#2B2B2B"), Height = 25, ContextMenu = menu };
        DockPanel.SetDock(toggle, Dock.Right);
        chrome.Children.Add(toggle);
        DockPanel.SetDock(drag, Dock.Right);
        chrome.Children.Add(drag);
        if (shelf)
        {
            // The project browser supplies its own tabs. Align its docking controls with the other pane headers.
            chrome.HorizontalAlignment = HorizontalAlignment.Right;
            chrome.VerticalAlignment = VerticalAlignment.Top;
            return new Grid { Background = Surface, ClipToBounds = true, Children = { child, chrome } };
        }
        chrome.Children.Add(grip);
        DockPanel.SetDock(chrome, Dock.Top);
        return new DockPanel { Background = Surface, ClipToBounds = true, Children = { chrome, child } };
    }

    void BindDrag(Control grip, int id)
    {
        PixelPoint? start = null;
        Point At(PointerEventArgs e) => this.PointToClient(grip.PointToScreen(e.GetPosition(grip)));
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            start = grip.PointToScreen(e.GetPosition(grip));
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (start is not { } origin) return;
            var p = At(e);
            var delta = p - this.PointToClient(origin);
            if (double.Hypot(delta.X, delta.Y) < 5) return;
            ShowTarget(id, SideAt(p));
        };
        grip.PointerReleased += (_, e) =>
        {
            if (start is null) return;
            bool drop = target.IsVisible;
            var pos = grip.PointToScreen(e.GetPosition(grip));
            var side = SideAt(this.PointToClient(pos));
            start = null;
            target.IsVisible = false;
            e.Pointer.Capture(null);
            if (drop) Move(id, side, pos);
        };
        grip.PointerCaptureLost += (_, _) => { start = null; target.IsVisible = false; };
    }

    Edge? SideAt(Point p)
    {
        if (!new Rect(Bounds.Size).Contains(p)) return null;
        if (p.X < Bounds.Width * .23) return Edge.Left;
        if (p.X > Bounds.Width * .77) return Edge.Right;
        if (p.Y < Bounds.Height * .28) return Edge.Top;
        if (p.Y > Bounds.Height * .72) return Edge.Bottom;
        return null;
    }

    void ShowTarget(int id, Edge? side)
    {
        double w = Bounds.Width, h = Bounds.Height;
        target.Margin = side switch
        {
            Edge.Left => new(4, 4, w * .77, 4),
            Edge.Right => new(w * .77, 4, 4, 4),
            Edge.Top => new(w * .23, 4, w * .23, h * .72),
            Edge.Bottom => new(w * .23, h * .72, w * .23, 4),
            _ => new(w * .23, h * .28, w * .23, h * .28)
        };
        int other = Array.FindIndex(state.Panes, p => p.Side == side && !p.Floating);
        dropHint.Text = side == null ? "浮动窗口" :
            other != -1 && other != id ? "与「" + Names[other] + "」交换" : "停靠至" + Sides[(int)side];
        target.IsVisible = true;
    }

    void Move(int id, Edge? destination, PixelPoint? point = null)
    {
        if (state.Dual) SetDual(false);
        Remember();
        var pane = state.Panes[id];
        if (destination is { } edge)
        {
            var other = state.Panes.FirstOrDefault(p => p.Side == edge);
            if (other != null) other.Side = pane.Side;
            pane.Side = edge;
            pane.Floating = false;
            ReleaseWindow(id);
        }
        else
        {
            pane.Floating = true;
            if (point.HasValue)
            {
                pane.X = point.Value.X - 80;
                pane.Y = point.Value.Y - 16;
            }
        }
        Apply();
        if (pane.Floating)
        {
            if (windows[id] is { } w && point.HasValue) w.Position = new(pane.X!.Value, pane.Y!.Value);
            else OpenWindow(id);
        }
        SaveLayout();
    }

    void Apply()
    {
        grid.ColumnDefinitions[2].MinWidth = state.Dual ? 488 : 365;
        centerFrame.Children.Remove(tools[2]);
        projectSplit.IsVisible = state.Dual;
        centerFrame.ColumnDefinitions[0].MinWidth = state.Dual ? 300 : 0;
        centerFrame.ColumnDefinitions[1].Width = new GridLength(state.Dual ? 3 : 0);
        centerFrame.ColumnDefinitions[2].MinWidth = state.Dual ? 185 : 0;
        centerFrame.ColumnDefinitions[2].Width = new GridLength(state.Dual ? Math.Clamp(state.BrowserWidth, 185, 550) : 0);
        if (state.Dual)
        {
            grid.Children.Remove(tools[2]); Grid.SetColumn(tools[2], 2); Grid.SetRow(tools[2], 0); Grid.SetRowSpan(tools[2], 1); centerFrame.Children.Add(tools[2]);
        }
        for (int i = 0; i < tools.Length; i++)
        {
            var pane = state.Panes[i];
            floatButtons[i].Content = Studio.VectorIcon(pane.Floating
                ? "M2 2H17V17H2Z M2 7H17 M6 7V17"
                : "M9 2H17V10 M17 2L8 11 M6 4H2V17H15V13", "BBBBBB", 13);
            ToolTip.SetTip(floatButtons[i], pane.Floating ? "返回停靠" : "浮动窗口");
            if (pane.Floating) { grid.Children.Remove(tools[i]); continue; }
            if (i == 2 && state.Dual) continue;
            switch (pane.Side)
            {
                case Edge.Left: Put(tools[i], 0, 0, 5); break;
                case Edge.Right: Put(tools[i], 4, 0, 5); break;
                case Edge.Top: Put(tools[i], 2, 0); break;
                case Edge.Bottom: Put(tools[i], 2, 4); break;
            }
        }
        foreach (var e in Enum.GetValues<Edge>())
        {
            bool shown = !(state.Dual && e == Edge.Bottom) && state.Panes.Any(p => p.Side == e && !p.Floating);
            splitters[(int)e].IsVisible = shown;
            var length = new GridLength(shown ? state.Sizes[(int)e] : 0);
            var seam = new GridLength(shown ? 3 : 0);
            switch (e)
            {
                case Edge.Left: grid.ColumnDefinitions[0].Width = length; grid.ColumnDefinitions[1].Width = seam; break;
                case Edge.Right: grid.ColumnDefinitions[4].Width = length; grid.ColumnDefinitions[3].Width = seam; break;
                case Edge.Bottom: grid.RowDefinitions[4].Height = length; grid.RowDefinitions[3].Height = seam; break;
                case Edge.Top: grid.RowDefinitions[0].Height = length; grid.RowDefinitions[1].Height = seam; break;
            }
        }
        Limits();
    }

    void LimitProjectWidth()
    {
        if (!state.Dual || centerFrame.Bounds.Width <= 0) return;
        // Reserve a usable viewport when the browser is wide and the window is resized.
        var max = Math.Clamp(centerFrame.Bounds.Width - 303, 185, 550);
        centerFrame.ColumnDefinitions[2].MaxWidth = max;
    }

    void Limits()
    {
        foreach (var e in new[] { Edge.Left, Edge.Right })
        {
            var column = grid.ColumnDefinitions[e == Edge.Left ? 0 : 4];
            int tool = Array.FindIndex(state.Panes, p => p.Side == e && !p.Floating);
            column.MinWidth = tool switch { -1 => 0, 0 => 210, 1 => 282, _ => 245 };
            column.MaxWidth = Math.Max(282, (Bounds.Width - grid.ColumnDefinitions[2].MinWidth - 6) * .5);
        }
        int count = state.Panes.Count(p => !p.Floating && p.Side is Edge.Top or Edge.Bottom);
        foreach (var e in new[] { Edge.Top, Edge.Bottom })
        {
            var row = grid.RowDefinitions[e == Edge.Top ? 0 : 4];
            row.MinHeight = splitters[(int)e].IsVisible ? 140 : 0;
            row.MaxHeight = Math.Max(160, (Bounds.Height - 245) / Math.Max(1, count));
        }
    }

    void OpenFloats(object? sender, EventArgs args)
    {
        if (!attached || closing) return;
        for (int i = 0; i < windows.Length; i++)
            if (state.Panes[i].Floating) OpenWindow(i);
    }

    void OpenWindow(int id)
    {
        if (windows[id] != null || closing) return;
        var p = state.Panes[id];
        var window = new Window
        {
            Title = Names[id] + "  /  Maxy",
            Background = Surface,
            Content = tools[id],
            Width = Math.Clamp(p.Width, 285, 1800),
            Height = Math.Clamp(p.Height, 175, 1200),
            MinWidth = id == 1 ? 282 : 265,
            MinHeight = 175,
            ShowInTaskbar = false,
            FontFamily = owner.FontFamily,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        if (p.X is int x && p.Y is int y && owner.Screens.ScreenFromPoint(new(x, y)) is { } monitor)
        {
            var rect = monitor.WorkingArea;
            window.Position = new(Math.Clamp(x, rect.X, Math.Max(rect.X, rect.Right - 140)),
                Math.Clamp(y, rect.Y + 30, Math.Max(rect.Y + 30, rect.Bottom - 80)));
            window.WindowStartupLocation = WindowStartupLocation.Manual;
        }
        windows[id] = window;
        window.Closing += (_, e) =>
        {
            if (e.CloseReason != WindowCloseReason.OwnerWindowClosing && !closing && windows[id] == window)
                CaptureWindow(window, p);
        };
        window.Closed += (_, _) =>
        {
            if (windows[id] != window) return;
            window.Content = null;
            windows[id] = null;
            if (attached && !closing && owner.IsVisible)
            {
                p.Floating = false;
                Apply();
                SaveLayout();
            }
        };
        window.Show(owner);
    }

    void ReleaseWindow(int id)
    {
        if (windows[id] is not { } window) return;
        windows[id] = null;
        window.Content = null;
        window.Close();
    }

    static void CaptureWindow(Window w, Placement p)
    {
        if (w.WindowState != WindowState.Normal || !w.IsVisible) return;
        p.X = w.Position.X; p.Y = w.Position.Y;
        p.Width = w.ClientSize.Width; p.Height = w.ClientSize.Height;
    }

    void Remember()
    {
        if (state.Dual) { state.BrowserWidth = centerFrame.ColumnDefinitions[2].Width.Value; StoreRatios?.Invoke(); }
        foreach (var e in Enum.GetValues<Edge>())
        {
            if (!splitters[(int)e].IsVisible) continue;
            state.Sizes[(int)e] = e switch
            {
                Edge.Left => grid.ColumnDefinitions[0].Width.Value,
                Edge.Right => grid.ColumnDefinitions[4].Width.Value,
                Edge.Bottom => grid.RowDefinitions[4].Height.Value,
                _ => grid.RowDefinitions[0].Height.Value
            };
        }
        for (int i = 0; i < windows.Length; i++)
            if (windows[i] is { } w) CaptureWindow(w, state.Panes[i]);
    }

    void Closing(object? sender, WindowClosingEventArgs args)
    {
        if (args.Cancel) return;
        SaveLayout();
        closing = true;
    }

    public void ResetLayout() => SetDual(false);

    Layout ReadLayout()
    {
        try
        {
            var data = JsonSerializer.Deserialize<Layout>(File.ReadAllText(layoutFile));
            if (data?.Panes is { Length: 3 } &&
                data.Panes.All(p => p != null && Enum.IsDefined(p.Side) && double.IsFinite(p.Width) && double.IsFinite(p.Height)) &&
                data.Panes.Select(p => p.Side).Distinct().Count() == 3 &&
                data.Sizes is { Length: 4 } && data.Sizes.All(v => v is >= 120 and <= 4096))
                return data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public void SaveLayout()
    {
        if (Program.Args.Any(a => a is "--verify" or "--verify-all" or "--verify-iteration")) return;
        Remember();
        try
        {
            var full = Path.GetFullPath(layoutFile);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            string tmp = full + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state));
            File.Move(tmp, full, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Layout save failed: " + ex.Message);
        }
    }
}
