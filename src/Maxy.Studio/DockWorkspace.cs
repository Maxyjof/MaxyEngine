using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Maxy.Studio;

/// <summary>One viewport anchor, four docking edges and independently owned tool windows.</summary>
sealed partial class DockWorkspace : UserControl
{
    enum Edge { Left, Right, Bottom, Top, Browser }
    sealed class Placement
    {
        public Edge Side { get; set; }
        public bool Floating { get; set; }
        public int Slot { get; set; }
        public bool Active { get; set; }
        public double Weight { get; set; } = 1;
        public int? X { get; set; }
        public int? Y { get; set; }
        public double Width { get; set; } = 380;
        public double Height { get; set; } = 560;
    }
    sealed class Layout
    {
        public int Version { get; set; }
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
    static readonly string[] Sides = ["左侧", "右侧", "底部", "顶部", "视图右侧"];
    static readonly IBrush Surface = Brush.Parse("#383838");
    static readonly IBrush Accent = Brush.Parse("#83B5ED");
    static readonly IBrush Seam = Brush.Parse("#202020");
    readonly Grid grid = new() { ColumnDefinitions = new("0,0,*,0,0"), RowDefinitions = new("0,0,*,0,0") };
    readonly Control[] tools = new Control[3];
    readonly Grid[] wells = Enum.GetValues<Edge>().Select(_ => new Grid { ClipToBounds = true }).ToArray();
    readonly Dictionary<int, Border> groups = [];
    readonly Control center;
    readonly Grid zoomHost = new() { IsVisible = false, Background = Surface };
    Panel? zoomOrigin;
    int lastFocus = 3;
    public Action<int>? MaximizedChanged;
    public int Maximized { get; private set; } = -1;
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
        RestoreMaximized();
        foreach (var i in Enumerable.Range(0, windows.Length)) ReleaseWindow(i);
        state = new Layout { Dual = enabled, Version = 1 };
        if (enabled) { state.Sizes = [262, 324, 230, 180]; state.Panes[2].Side = Edge.Browser; }
        Apply(); DualChanged?.Invoke(enabled); SaveLayout();
    }

    public DockWorkspace(Window owner, Control hierarchy, Control center, Control inspector, Control assets, string layoutFile)
    {
        this.owner = owner;
        this.center = center;
        center.AddHandler(PointerPressedEvent, (_, _) => lastFocus = 3, RoutingStrategies.Tunnel, true);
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
        tools[0] = hierarchy;
        tools[1] = inspector;
        tools[2] = assets;
        for (int i = 0; i < tools.Length; i++)
        {
            int id = i;
            tools[id].AddHandler(PointerPressedEvent, (_, _) => lastFocus = id, RoutingStrategies.Tunnel, true);
            tools[id].GotFocus += (_, _) => lastFocus = id;
        }
        Put(wells[0], 0, 0, 5); Put(wells[1], 4, 0, 5);
        Put(wells[2], 2, 4); Put(wells[3], 2, 0);
        Grid.SetColumn(wells[4], 2);
        centerFrame.Children.Add(wells[4]);
        foreach (var edge in Enum.GetValues<Edge>().Take(4))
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
        Content = new Grid { Children = { grid, zoomHost, target } };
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
            RestoreMaximized();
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

    void LimitProjectWidth()
    {
        if (!wells[4].IsVisible || centerFrame.Bounds.Width <= 0) return;
        // Reserve a usable viewport when the browser is wide and the window is resized.
        var max = Math.Clamp(centerFrame.Bounds.Width - 303, MinimumWidth(Edge.Browser), 550);
        centerFrame.ColumnDefinitions[2].MaxWidth = max;
    }

    void Limits()
    {
        foreach (var e in new[] { Edge.Left, Edge.Right })
        {
            var column = grid.ColumnDefinitions[e == Edge.Left ? 0 : 4];
            column.MinWidth = MinimumWidth(e);
            column.MaxWidth = Math.Max(282, (Bounds.Width - grid.ColumnDefinitions[2].MinWidth - 6) * .5);
        }
        int count = splitters.Skip(2).Count(s => s.IsVisible);
        foreach (var e in new[] { Edge.Top, Edge.Bottom })
        {
            var row = grid.RowDefinitions[e == Edge.Top ? 0 : 4];
            row.MinHeight = !splitters[(int)e].IsVisible ? 0 : state.Dual && state.Panes[0].Side == e ? 285 : 140;
            row.MaxHeight = Math.Max(row.MinHeight, (Bounds.Height - 245) / Math.Max(1, count));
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
            Content = Pane([id], id),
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
            Unparent(tools[id]);
            window.Content = null;
            windows[id] = null;
            if (attached && !closing && owner.IsVisible)
            {
                RestoreMaximized();
                p.Floating = false;
                Activate(id);
                Apply();
                SaveLayout();
            }
        };
        window.KeyDown += (_, e) =>
        {
            if (e.Handled) return;
            if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Shift) ToggleMaximize(id);
            else if (e.Key == Key.Escape && window.WindowState == WindowState.Maximized) window.WindowState = WindowState.Normal;
            else return;
            e.Handled = true;
        };
        window.Show(owner);
    }

    void ReleaseWindow(int id)
    {
        if (windows[id] is not { } window) return;
        windows[id] = null;
        Unparent(tools[id]);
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
        if (Maximized >= 0) return;
        if (wells[4].IsVisible) state.BrowserWidth = centerFrame.ColumnDefinitions[2].Width.Value;
        if (state.Dual) StoreRatios?.Invoke();
        foreach (var edge in Enum.GetValues<Edge>()) RememberSplits(edge);
        foreach (var e in Enum.GetValues<Edge>().Take(4))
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
        RestoreMaximized();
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
                data.Panes.All(p => p.Slot is >= 0 and < 3 && p.Weight is > 0 and < 1e6) &&
                double.IsFinite(data.SceneRatio) && double.IsFinite(data.LogRatio) && double.IsFinite(data.BrowserWidth) &&
                data.Sizes is { Length: 4 } && data.Sizes.All(v => v is >= 120 and <= 4096))
            {
                if (data.Version == 0 && data.Dual) data.Panes[2].Side = Edge.Browser;
                data.Version = 1;
                return data;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new() { Version = 1 };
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
