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
        public Placement[] Panes { get; set; } =
        [
            new() { Side = Edge.Left },
            new() { Side = Edge.Right },
            new() { Side = Edge.Bottom, Width = 810, Height = 320 }
        ];
        public double[] Sizes { get; set; } = [235, 290, 192, 180];
    }

    static readonly string[] Names = ["场景层级", "属性检查器", "项目与控制台"];
    static readonly string[] Sides = ["左侧", "右侧", "底部", "顶部"];
    static readonly IBrush Surface = Brush.Parse("#20222A");
    static readonly IBrush Accent = Brush.Parse("#90ABFF");
    static readonly IBrush Muted = Brush.Parse("#9099AF");
    static readonly IBrush Seam = Brush.Parse("#12141A");
    readonly Grid grid = new() { ColumnDefinitions = new("0,0,*,0,0"), RowDefinitions = new("0,0,*,0,0") };
    readonly Control[] tools = new Control[3];
    readonly Button[] floatButtons = new Button[3];
    readonly Window?[] windows = new Window?[3];
    readonly GridSplitter[] splitters = new GridSplitter[4];
    readonly Window owner;
    readonly string layoutFile;
    readonly Border target = new()
    {
        IsVisible = false, IsHitTestVisible = false, CornerRadius = new(6),
        BorderBrush = Accent, Background = Brush.Parse("#484B74CE"), BorderThickness = new(2)
    };
    readonly TextBlock dropHint = new()
    {
        Foreground = Brushes.White, FontWeight = FontWeight.SemiBold, FontSize = 13,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    Layout state;
    bool attached, closing;

    public DockWorkspace(Window owner, Control hierarchy, Control center, Control inspector, Control assets, string layoutFile)
    {
        this.owner = owner;
        this.layoutFile = layoutFile;
        state = ReadLayout();
        ClipToBounds = true;
        Background = Seam;
        grid.ColumnDefinitions[2].MinWidth = 365;
        grid.RowDefinitions[2].MinHeight = 235;
        Put(center, 2, 2);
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
            Background = Brush.Parse("#DE253552"), CornerRadius = new(4), Child = dropHint,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Padding = new(14, 9)
        };
        Content = new Grid { Children = { grid, target } };
        Apply();
        SizeChanged += (_, _) => Limits();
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
        var title = new StackPanel { Orientation = shelf ? Orientation.Vertical : Orientation.Horizontal, Spacing = 9 };
        var dots = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M1 1h2M6 1h2M1 6h2M6 6h2M1 11h2M6 11h2"),
            StrokeThickness = 2, Stroke = Muted, Width = 10, Height = 13,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        title.Children.Add(dots);
        if (!shelf) title.Children.Add(new TextBlock
        {
            Text = Names[id], Foreground = Brush.Parse("#E6E9F2"), FontWeight = FontWeight.SemiBold,
            FontSize = 13, VerticalAlignment = VerticalAlignment.Center
        });
        var grip = new Border
        {
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll),
            Padding = shelf ? new(0, 9) : new(11, 0), Child = title
        };
        title.VerticalAlignment = shelf ? VerticalAlignment.Top : VerticalAlignment.Center;
        ToolTip.SetTip(grip, "拖到边缘停靠或交换面板，拖到中间浮动。右键选择位置。");
        BindDrag(grip, id);

        var toggle = floatButtons[id] = new Button
        {
            Width = 23, Height = 25, Padding = default, Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = false, Foreground = Muted, FontSize = 15, Margin = shelf ? new(0, 3) : new(5, 0)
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
        grip.ContextMenu = menu;

        var chrome = new DockPanel { Background = Brush.Parse("#242731") };
        DockPanel.SetDock(toggle, shelf ? Dock.Top : Dock.Right);
        chrome.Children.Add(toggle);
        chrome.Children.Add(grip);
        if (shelf) chrome.Width = 23; else chrome.Height = 34;
        DockPanel.SetDock(chrome, shelf ? Dock.Left : Dock.Top);
        return new DockPanel { Background = Surface, ClipToBounds = true, Children = { chrome, child } };
    }

    void BindDrag(Border grip, int id)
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
        for (int i = 0; i < tools.Length; i++)
        {
            var pane = state.Panes[i];
            floatButtons[i].Content = pane.Floating ? "↙" : "↗";
            ToolTip.SetTip(floatButtons[i], pane.Floating ? "返回停靠" : "浮动窗口");
            if (pane.Floating) { grid.Children.Remove(tools[i]); continue; }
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
            bool shown = state.Panes.Any(p => p.Side == e && !p.Floating);
            splitters[(int)e].IsVisible = shown;
            var length = new GridLength(shown ? state.Sizes[(int)e] : 0);
            var seam = new GridLength(shown ? 5 : 0);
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

    void Limits()
    {
        foreach (var e in new[] { Edge.Left, Edge.Right })
        {
            var column = grid.ColumnDefinitions[e == Edge.Left ? 0 : 4];
            int tool = Array.FindIndex(state.Panes, p => p.Side == e && !p.Floating);
            column.MinWidth = tool switch { -1 => 0, 0 => 185, _ => 245 };
            column.MaxWidth = Math.Max(275, (Bounds.Width - 385) * .5);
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
            Title = Names[id] + "  /  Maxy", Background = Surface, Content = tools[id],
            Width = Math.Clamp(p.Width, 285, 1800), Height = Math.Clamp(p.Height, 175, 1200),
            MinWidth = 265, MinHeight = 175, ShowInTaskbar = false, FontFamily = owner.FontFamily,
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

    public void ResetLayout()
    {
        for (int i = 0; i < windows.Length; i++) ReleaseWindow(i);
        state = new();
        Apply();
        SaveLayout();
    }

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
