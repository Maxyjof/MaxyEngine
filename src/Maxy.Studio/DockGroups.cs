using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class DockWorkspace
{
    // One slot is a tab group. Each edge can contain multiple weighted slots.
    // The central camera host stays attached when tools are rearranged.
    IEnumerable<int[]> Slots(Edge side) => Enumerable.Range(0, tools.Length)
        .Where(i => !state.Panes[i].Floating && state.Panes[i].Side == side)
        .GroupBy(i => state.Panes[i].Slot).OrderBy(g => g.Key)
        .Select(g => g.ToArray());

    int Active(int[] ids) => ids.FirstOrDefault(i => state.Panes[i].Active, ids[0]);
    void Activate(int id)
    {
        var p = state.Panes[id];
        foreach (var other in state.Panes)
            if (other.Side == p.Side && other.Slot == p.Slot) other.Active = other == p;
        lastFocus = id;
    }

    static void Unparent(Control control)
    {
        if (control.Parent is Panel parent) parent.Children.Remove(control);
    }

    int MinimumWidth(Edge side) => Slots(side).SelectMany(g => g).Select(id =>
        id switch { 0 => 210, 1 => 282, _ => 191 }).DefaultIfEmpty(0).Max();

    static bool Across(Edge side) => side is Edge.Top or Edge.Bottom;

    void RememberSplits(Edge side)
    {
        var host = wells[(int)side];
        var slots = Slots(side).ToArray();
        if (slots.Length <= 1) return;
        for (int i = 0; i < slots.Length; i++)
        {
            double weight = Across(side) ? host.ColumnDefinitions[2 * i].Width.Value : host.RowDefinitions[2 * i].Height.Value;
            foreach (var id in slots[i]) state.Panes[id].Weight = Math.Clamp(weight, .001, 100000);
        }
    }

    void Fill(Edge side)
    {
        var host = wells[(int)side];
        host.Children.Clear();
        host.ColumnDefinitions.Clear();
        host.RowDefinitions.Clear();
        var slots = Slots(side).ToArray();
        host.IsVisible = slots.Length != 0;
        bool across = Across(side);
        void Insert(Control c, GridLength size, int min)
        {
            if (across)
            {
                Grid.SetColumn(c, host.ColumnDefinitions.Count);
                host.ColumnDefinitions.Add(new ColumnDefinition { Width = size, MinWidth = min });
            }
            else
            {
                Grid.SetRow(c, host.RowDefinitions.Count);
                host.RowDefinitions.Add(new RowDefinition { Height = size, MinHeight = min });
            }
            host.Children.Add(c);
        }
        foreach (var ids in slots)
        {
            if (host.Children.Count > 0)
            {
                var splitter = new GridSplitter
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    ResizeDirection = across ? GridResizeDirection.Columns : GridResizeDirection.Rows,
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext, Background = Seam, Focusable = false,
                    ShowsPreview = true
                };
                splitter.PointerEntered += (_, _) => splitter.Background = Accent;
                splitter.PointerExited += (_, _) => splitter.Background = Seam;
                splitter.DragCompleted += (_, _) => Dispatcher.UIThread.Post(SaveLayout);
                Insert(splitter, new GridLength(4), 4);
            }
            var id = Active(ids);
            var box = new Border { ClipToBounds = true, Background = Surface, Child = Pane(ids, id) };
            foreach (int i in ids) groups[i] = box;
            int minimum = across ? Math.Min(190, 325 / slots.Length) : state.Dual && ids.Contains(0) ? 265 : 120;
            Insert(box, new GridLength(state.Panes[id].Weight, GridUnitType.Star), minimum);
        }
    }

    void Apply()
    {
        groups.Clear();
        for (int i = 0; i < tools.Length; i++)
            if (windows[i] == null) Unparent(tools[i]);
        foreach (var edge in Enum.GetValues<Edge>()) Fill(edge);
        bool hasBrowser = wells[4].IsVisible;
        int browserMin = MinimumWidth(Edge.Browser);
        grid.ColumnDefinitions[2].MinWidth = hasBrowser ? 303 + browserMin : 365;
        centerFrame.ColumnDefinitions[0].MinWidth = hasBrowser ? 300 : 0;
        centerFrame.ColumnDefinitions[1].Width = new GridLength(hasBrowser ? 3 : 0);
        centerFrame.ColumnDefinitions[2].MinWidth = browserMin;
        centerFrame.ColumnDefinitions[2].Width = new GridLength(hasBrowser ? Math.Clamp(state.BrowserWidth, browserMin, 550) : 0);
        projectSplit.IsVisible = hasBrowser;
        for (int e = 0; e < 4; e++)
        {
            bool shown = splitters[e].IsVisible = wells[e].IsVisible;
            var size = new GridLength(shown ? state.Sizes[e] : 0);
            var seam = new GridLength(shown ? 3 : 0);
            if (e < 2)
            {
                grid.ColumnDefinitions[e == 0 ? 0 : 4].Width = size;
                grid.ColumnDefinitions[e == 0 ? 1 : 3].Width = seam;
            }
            else
            {
                grid.RowDefinitions[e == 2 ? 4 : 0].Height = size;
                grid.RowDefinitions[e == 2 ? 3 : 1].Height = seam;
            }
        }
        Limits();
        LimitProjectWidth();
    }

    public int PaneAt(Control? source)
    {
        if (Maximized >= 0) return Maximized;
        if (source != null)
        {
            if (source == center || center.IsVisualAncestorOf(source)) return 3;
            foreach (var (id, host) in groups)
                if (host == source || host.IsVisualAncestorOf(source))
                    return groups.Keys.First(i => groups[i] == host && tools[i].Parent != null);
            for (int i = 0; i < tools.Length; i++)
                if (source == tools[i] || tools[i].IsVisualAncestorOf(source)) return i;
        }
        return lastFocus;
    }

    public void ShowPane(int id)
    {
        RestoreMaximized();
        lastFocus = id;
        if (id == 3) return;
        if (windows[id] is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            return;
        }
        if (tools[id].Parent != null) return;
        Remember();
        Activate(id);
        Apply();
        SaveLayout();
    }

    public void RestoreMaximized()
    {
        if (Maximized < 0) return;
        var child = zoomHost.Children[0];
        zoomHost.Children.Clear();
        zoomOrigin!.Children.Add(child);
        zoomOrigin = null;
        zoomHost.IsVisible = false;
        grid.IsVisible = true;
        Maximized = -1;
        MaximizedChanged?.Invoke(-1);
    }

    public void ToggleMaximize(int id)
    {
        if ((uint)id > 3) return;
        if (Maximized == id) { RestoreMaximized(); return; }
        ShowPane(id);
        if (id < 3 && windows[id] is { } w)
        {
            w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        Control child = id == 3 ? center : groups[id];
        if (child.Parent is not Panel parent) return;
        Remember();
        zoomOrigin = parent;
        parent.Children.Remove(child);
        zoomHost.Children.Add(child);
        grid.IsVisible = false;
        zoomHost.IsVisible = true;
        Maximized = id;
        MaximizedChanged?.Invoke(id);
    }

    enum Kind { Float, Return, Join, Before, After, Nothing }
    readonly record struct Destination(Kind Kind, Edge Side = Edge.Left, int Other = -1, Rect Preview = default);

    void Move(int id, Destination d, PixelPoint? point = null)
    {
        RestoreMaximized();
        if (d.Kind == Kind.Nothing) return;
        Remember();
        var pane = state.Panes[id];
        if (d.Kind == Kind.Float)
        {
            if (windows[id] is { } w)
            {
                if (point is { } pos) w.Position = new(pos.X - 80, pos.Y - 16);
                return;
            }
            pane.Floating = true;
            if (point is { } p) { pane.X = p.X - 80; pane.Y = p.Y - 16; }
            Apply();
            OpenWindow(id);
        }
        else
        {
            ReleaseWindow(id);
            if (d.Kind != Kind.Return)
            {
                // Compact slots first. Temporarily excluding this panel also covers
                // splitting a tab back out into a neighbouring slot on the same side.
                pane.Floating = true;
                var slots = Slots(d.Side).ToList();
                int at = slots.FindIndex(ids => ids.Contains(d.Other));
                if (d.Kind == Kind.Join && at >= 0)
                {
                    pane.Weight = state.Panes[slots[at][0]].Weight;
                    slots[at] = [.. slots[at], id];
                }
                else
                {
                    pane.Weight = slots.Count == 0 ? 1 : slots.Average(ids => state.Panes[ids[0]].Weight);
                    slots.Insert(at < 0 ? slots.Count : at + (d.Kind == Kind.Before ? 0 : 1), [id]);
                }
                for (int i = 0; i < slots.Count; i++)
                    foreach (var member in slots[i]) state.Panes[member].Slot = i;
                pane.Side = d.Side;
            }
            pane.Floating = false;
            Activate(id);
            Apply();
        }
        SaveLayout();
    }

    public void BindAssetTab(Control tab)
    {
        tab.ContextMenu = Menu(2);
        BindDrag(tab, 2, true);
    }

    ContextMenu Menu(int id)
    {
        var menu = new ContextMenu();
        MenuItem Add(string text, Action run)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
            return item;
        }
        var max = Add("最大化", () => ToggleMaximize(id));
        menu.Opening += (_, _) => max.Header = (Maximized == id || windows[id]?.WindowState == WindowState.Maximized
            ? "还原" : "最大化") + "    Shift+Space";
        var pop = Add("浮动窗口", () => Move(id, new(state.Panes[id].Floating ? Kind.Return : Kind.Float)));
        menu.Opening += (_, _) => pop.Header = state.Panes[id].Floating ? "返回停靠" : "浮动窗口";
        menu.Items.Add(new Separator());
        foreach (var side in Enum.GetValues<Edge>().Take(4))
            Add("停靠至" + Sides[(int)side], () => Move(id, new(Kind.After, side)));
        var joins = new List<(MenuItem Item, int Index)>();
        for (int i = 0; i < tools.Length; i++)
        {
            if (i == id) continue;
            int k = i;
            var tab = Add("合并到「" + Names[k] + "」", () => Move(id, new(Kind.Join, state.Panes[k].Side, k)));
            joins.Add((tab, k));
        }
        menu.Opening += (_, _) =>
        {
            foreach (var (item, index) in joins) item.IsEnabled = !state.Panes[index].Floating;
        };
        menu.Items.Add(new Separator());
        Add("重置当前布局", () => SetDual(Dual));
        return menu;
    }

    Control Pane(int[] ids, int active)
    {
        bool shelf = ids.Length == 1 && active == 2;
        var panel = new Grid { RowDefinitions = new(shelf ? "*" : "25,*"), ClipToBounds = true };
        var body = tools[active];
        Grid.SetRow(body, shelf ? 0 : 1);
        panel.Children.Add(body);
        var header = new DockPanel
        {
            Height = 25, Background = Brush.Parse("#2B2B2B"), VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = shelf ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            ContextMenu = Menu(active), LastChildFill = !shelf
        };
        panel.Children.Add(header);
        bool floating = state.Panes[active].Floating;
        var toggle = new Button
        {
            Width = 22, Height = 21, Padding = default, Background = Brushes.Transparent,
            BorderThickness = default, CornerRadius = new(2), HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Focusable = false, Margin = new(0, 0, 2, 0),
            Content = Studio.VectorIcon(floating ? "M2 2H17V17H2Z M2 7H17 M6 7V17"
                : "M9 2H17V10 M17 2L8 11 M6 4H2V17H15V13", "BBBBBB", 13)
        };
        ToolTip.SetTip(toggle, floating ? "返回停靠" : "浮动窗口");
        toggle.Click += (_, _) => Move(active, new(floating ? Kind.Return : Kind.Float));
        DockPanel.SetDock(toggle, Dock.Right);
        header.Children.Add(toggle);
        var drag = new Border
        {
            Tag = $"DockGrip.{active}",
            Child = Studio.VectorIcon("M1 1h2M6 1h2M1 6h2M6 6h2M1 11h2M6 11h2", "999999", 12),
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll), Width = 22
        };
        DockPanel.SetDock(drag, Dock.Right);
        header.Children.Add(drag);
        BindDrag(drag, active);
        if (shelf) return panel;
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        string[] icons =
        [
            "M2 1H8V6H2Z M5 6V16H10 M5 10H10 M10 8H16V12H10Z M10 14H16V18H10Z",
            "M1 4H5 M9 4H17 M5 2H9V6H5Z M1 10H11 M15 10H17 M11 8H15V12H11Z M1 16H5 M9 16H17 M5 14H9V18H5Z",
            "M1 3H7L9 5H17V16H1Z M1 8H17"
        ];
        foreach (var id in ids)
        {
            bool selected = id == active;
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            var icon = Studio.VectorIcon(icons[id], id == 2 ? "DFBE82" : "C8C8C8", 13);
            title.Children.Add(icon);
            title.Children.Add(new TextBlock
            {
                Text = id == 2 ? "项目" : Names[id], Foreground = Brush.Parse(selected ? "#EBEBEB" : "#B8B8B8"),
                FontSize = 12, VerticalAlignment = VerticalAlignment.Center
            });
            var grip = new Border
            {
                Background = selected ? Surface : Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.SizeAll), Child = title,
                BorderBrush = selected ? Accent : Brushes.Transparent,
                BorderThickness = new(0, 2, 0, 0), Padding = new(8, 0, 8, 2), ContextMenu = Menu(id)
            };
            tabs.Children.Add(grip);
            BindDrag(grip, id);
            if (ids.Length > 1)
                header.SizeChanged += (_, _) =>
                {
                    bool slim = header.Bounds.Width < 46 + 71 * ids.Length;
                    icon.IsVisible = !slim;
                    grip.Padding = new(slim ? 5 : 8, 0, slim ? 5 : 8, 2);
                };
        }
        header.Children.Add(tabs);
        return panel;
    }

    void BindDrag(Control grip, int id, bool button = false)
    {
        PixelPoint? start = null;
        bool dragging = false;
        ToolTip.SetTip(grip, "双击最大化，拖到面板中央合并或两端分割，拖到空白处浮动。右键选择位置。");
        grip.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            lastFocus = id;
            if (e.ClickCount == 2)
            {
                e.Handled = true;
                ToggleMaximize(id);
                return;
            }
            start = grip.PointToScreen(e.GetPosition(grip));
            if (!button) { e.Pointer.Capture(grip); e.Handled = true; }
        }, RoutingStrategies.Tunnel, true);
        grip.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (start is not { } origin || Maximized >= 0 || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            var p = this.PointToClient(grip.PointToScreen(e.GetPosition(grip)));
            var delta = p - this.PointToClient(origin);
            if (!dragging && double.Hypot(delta.X, delta.Y) < 5) return;
            dragging = true;
            ShowTarget(At(id, p));
        }, RoutingStrategies.Tunnel, true);
        grip.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (start == null) return;
            var pos = grip.PointToScreen(e.GetPosition(grip));
            var d = At(id, this.PointToClient(pos));
            bool drop = dragging;
            start = null;
            target.IsVisible = dragging = false;
            if (button && !drop) return;
            e.Pointer.Capture(null);
            e.Handled = true;
            if (drop) Move(id, d, pos);
            else if (Maximized != id) ShowPane(id);
        }, RoutingStrategies.Tunnel, true);
        grip.PointerCaptureLost += (_, _) =>
        {
            start = null;
            if (dragging) target.IsVisible = dragging = false;
        };
    }

    Destination At(int id, Point p)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var floating = new Destination(Kind.Float, Preview: new(w * .29, h * .29, w * .42, h * .42));
        if (!new Rect(Bounds.Size).Contains(p)) return floating;
        foreach (var (other, host) in groups)
        {
            if (other == id || host.TranslatePoint(default, this) is not Point origin) continue;
            var rect = new Rect(origin, host.Bounds.Size);
            if (!rect.Contains(p)) continue;
            var side = state.Panes[other].Side;
            bool x = Across(side);
            double f = x ? (p.X - rect.X) / rect.Width : (p.Y - rect.Y) / rect.Height;
            if (f is >= .25 and <= .75) return new(Kind.Join, side, other, rect);
            bool before = f < .25;
            Rect half = x ? new(before ? rect.X : rect.Center.X, rect.Y, rect.Width / 2, rect.Height)
                : new(rect.X, before ? rect.Y : rect.Center.Y, rect.Width, rect.Height / 2);
            return new(before ? Kind.Before : Kind.After, side, other, half);
        }
        if (center.TranslatePoint(default, this) is not Point where) return floating;
        var c = new Rect(where, center.Bounds.Size);
        if (!c.Contains(p)) return new(Kind.Nothing);
        if (p.X < c.X + c.Width * .2)
            return new(Kind.After, Edge.Left, Preview: new(0, 0, Math.Max(215, w * .2), h));
        if (p.X > c.Right - c.Width * .2)
            return new(Kind.After, Edge.Right, Preview: new(w * .78, 0, w * .22, h));
        if (p.Y < c.Y + c.Height * .23)
            return new(Kind.After, Edge.Top, Preview: new(c.X, 0, c.Width, h * .25));
        if (p.Y > c.Bottom - c.Height * .23)
            return new(Kind.After, Edge.Bottom, Preview: new(c.X, h * .75, c.Width, h * .25));
        return floating;
    }

    void ShowTarget(Destination d)
    {
        if (d.Kind == Kind.Nothing) { target.IsVisible = false; return; }
        var r = d.Preview;
        target.Margin = new(r.X + 3, r.Y + 3, Bounds.Width - r.Right + 3, Bounds.Height - r.Bottom + 3);
        dropHint.Text = d.Kind switch
        {
            Kind.Join => "合并为标签页",
            Kind.Float => "浮动窗口",
            _ when d.Other >= 0 => Across(d.Side)
                ? (d.Kind == Kind.Before ? "向左分割" : "向右分割")
                : (d.Kind == Kind.Before ? "向上分割" : "向下分割"),
            _ => "停靠至" + Sides[(int)d.Side]
        };
        target.IsVisible = true;
    }
}
