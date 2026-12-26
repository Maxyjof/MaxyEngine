using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly record struct TreeDestination(Guid? Parent, Guid? Anchor = null, bool After = false);
    sealed record TreePress(Document Scene, IPointer Pointer, Point Start, int Index, bool CollapseOnClick, Guid[] Ids);
    TreePress? pressedRow;
    ScrollViewer hierarchyScroll = null!;
    readonly Border dropGuide = new() { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top, IsVisible = false };
    readonly TextBlock dropText = Label("", White, 11);
    bool movingRows;

    static HashSet<Guid> BlockedParents(Document scene, IEnumerable<Guid> ids)
    {
        var blocked = new HashSet<Guid>();
        var children = scene.Items.ToLookup(n => n.Parent);
        var pending = new Stack<Guid>(ids);
        while (pending.TryPop(out var id))
            if (blocked.Add(id)) foreach (var n in children[id]) pending.Push(n.Id);
        return blocked;
    }

    void CommitHierarchyMove(Document scene, Guid[] ids, TreeDestination destination)
    {
        if (view.Game != null || !ReferenceEquals(scene, view.Scene)) return;
        try
        {
            var next = HierarchyEdit.Move(scene, ids, destination.Parent, destination.Anchor, destination.After);
            if (ReferenceEquals(scene, next)) return;
            var old = scene.Items.ToDictionary(n => n.Id);
            var kinds = project.Module.Prefabs.ToDictionary(p => p.Kind);
            foreach (var n in next.Items)
            {
                if (old[n.Id].Parent == n.Parent) continue;
                var def = kinds[n.Kind];
                if (n.Parent != null && def.RootOnly)
                    throw new InvalidDataException($"{n.Name} 只能位于场景根节点。");
                if (!new LocalPose(n).Fits(def))
                    throw new InvalidDataException($"{n.Name} 保持世界变换后超出了本地变换限制。");
            }
            sceneFolded = false;
            for (var current = destination.Parent; current is Guid parent; current = old[parent].Parent)
                foldedNodes.Remove(parent);
            var indices = next.Items.Select((n, i) => (n.Id, i)).ToDictionary(t => t.Id, t => t.i);
            search.Text = "";
            Edit(next);
            if (!ReferenceEquals(view.Scene, next)) return;
            Select(ids.Select(id => indices[id]).ToArray(), false);
            selectionAnchor = ids[^1];
            var row = tree.Children.FirstOrDefault(c => Equals(c.Tag, selectionAnchor));
            if (row != null) Dispatcher.UIThread.Post(() => { if (row.Parent == tree) row.BringIntoView(); }, DispatcherPriority.Loaded);
        }
        catch (InvalidDataException e) { Log(e.Message, LogLevel.Warning); }
    }

    void ParentCommands(ItemCollection menu, Node[] nodes, Func<bool> current)
    {
        var scene = view.Scene;
        var ids = nodes.Select(n => n.Id).ToArray();
        var blocked = BlockedParents(scene, ids);
        var eligible = view.Game == null && nodes.All(n => project.Module.Prefabs.Any(p => p.Kind == n.Kind && !p.RootOnly));
        menu.Add(NodeCommand("设置父级…", ParentNodeIcon, async () =>
        {
            if (!current()) return;
            var dialog = ParentPicker(scene, blocked);
            var parent = await dialog.ShowDialog<Guid?>(this);
            if (parent != null && current()) CommitHierarchyMove(scene, ids, new(parent));
        }, eligible && blocked.Count < scene.Items.Length));
        menu.Add(NodeCommand("解除父级", "M2 1H8V7H2Z M5 7V14H7 M12 11H18V17H12Z M11 9L8 18", () =>
        {
            if (current()) CommitHierarchyMove(scene, ids, new(null));
        }, view.Game == null && nodes.Any(n => n.Parent is Guid id && !blocked.Contains(id))));
    }

    Window ParentPicker(Document scene, HashSet<Guid> blocked)
    {
        var dialog = new Window
        {
            Title = "设置父级", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 400, Height = 436, MinWidth = 315, MinHeight = 260,
            Icon = Icon, FontFamily = FontFamily, Background = Ink(PanelColor), ShowInTaskbar = false
        };
        var filter = new TextBox { FontSize = 12 };
        var list = new ListBox { Background = Ink(Inset), FontSize = 12, Margin = new(5, 4) };
        var items = scene.Items.ToDictionary(n => n.Id);
        var choices = scene.Items.Where(n => !blocked.Contains(n.Id)).Select(n =>
            (n.Id, Text: $"{n.Name}    ·    {(n.Parent is Guid p ? items[p].Name : "场景根节点")}    #{n.Id.ToString("N")[^6..]}")).ToArray();
        var matches = choices;
        void Accept()
        {
            if ((uint)list.SelectedIndex < (uint)matches.Length) dialog.Close((Guid?)matches[list.SelectedIndex].Id);
        }
        var accept = Btn("确定", Accept, true);
        void Filter()
        {
            matches = choices.Where(c => c.Text.Contains(filter.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
            list.ItemsSource = matches.Select(c => c.Text).ToArray();
            list.SelectedIndex = matches.Length > 0 ? 0 : -1;
            accept.IsEnabled = matches.Length > 0;
        }
        filter.TextChanged += (_, _) => Filter();
        Filter();
        var body = new Grid { RowDefinitions = new("32,*,30,36"), Margin = new(10) };
        Put(body, SearchField(filter, "搜索父对象名称或编号"), 0);
        Put(body, list, 0, 1);
        Put(body, Label("移动后保持世界变换。自身和后代已隐藏。", Gray, 12), 0, 2);
        var actions = Row(6);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Children.Add(Btn("取消", () => dialog.Close()));
        actions.Children.Add(accept);
        Put(body, actions, 0, 3);
        dialog.Content = body;
        dialog.Opened += (_, _) => filter.Focus();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Accept();
            if (e.Key == Key.Escape) dialog.Close();
        };
        list.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual v && v.GetVisualAncestors().OfType<ListBoxItem>().Any()) Accept();
        };
        return dialog;
    }

    void BeginRowPress(int index, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(hierarchyScroll).Properties.IsLeftButtonPressed ||
            e.Source is Visual v && (v is Button || v.GetVisualAncestors().OfType<Button>().Any())) return;
        e.Handled = true;
        var scene = view.Scene;
        var startPoint = e.GetPosition(hierarchyScroll);
        int start = selectionAnchor.HasValue ? visibleNodes.FindIndex(i => scene.Items[i].Id == selectionAnchor.Value) : -1;
        bool defer = false;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && start >= 0)
        {
            int end = visibleNodes.IndexOf(index);
            Select(visibleNodes.GetRange(Math.Min(start, end), Math.Abs(start - end) + 1).ToArray(), false);
        }
        else
        {
            selectionAnchor = scene.Items[index].Id;
            bool additive = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            defer = view.Game == null && !additive && e.ClickCount == 1 && view.Selection.Count > 1 && view.Selection.Contains(index);
            if (!defer && (additive || view.Selection.Count != 1 || !view.Selection.Contains(index))) Select([index], additive);
        }
        if (e.ClickCount == 2) { ShowView(false); view.FrameSelection(); return; }
        if (view.Game != null || !view.Selection.Contains(index)) return;
        hierarchyScroll.Focus();
        pressedRow = new(scene, e.Pointer, startPoint, index, defer, view.Selection.Select(i => scene.Items[i].Id).ToArray());
        e.Pointer.Capture(hierarchyScroll);
    }

    void InstallRowDrag(Grid host, ScrollViewer scroll)
    {
        hierarchyScroll = scroll;
        scroll.Focusable = true;
        var hint = Box(dropText, "25394E", 4, 2);
        hint.IsHitTestVisible = false;
        hint.IsVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Top;
        hint.HorizontalAlignment = HorizontalAlignment.Left;
        dropText.TextTrimming = TextTrimming.CharacterEllipsis;
        Put(host, dropGuide, 0, 1);
        Put(host, hint, 0, 1);
        var autoScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        Point pointer = default;
        HashSet<Guid>? invalid = null;
        TreeDestination? drop = null;
        void Reset()
        {
            autoScroll.Stop();
            pressedRow = null;
            invalid = null;
            movingRows = hint.IsVisible = dropGuide.IsVisible = false;
            drop = null;
        }
        void Cancel()
        {
            var held = pressedRow?.Pointer;
            Reset();
            if (held?.Captured == scroll) held.Capture(null);
        }
        void Preview()
        {
            if (pressedRow is not { } press) return;
            if (!ReferenceEquals(press.Scene, view.Scene) || view.Game != null) { Cancel(); return; }
            drop = null;
            hint.IsVisible = dropGuide.IsVisible = false;
            // Selecting a new row replaces the visual children. Never interpret an
            // unarranged row as a blank-area drop on a quick click-and-drag.
            if (!tree.IsArrangeValid) scroll.UpdateLayout();
            var local = scroll.TranslatePoint(pointer, tree);
            if (!new Rect(scroll.Bounds.Size).Contains(pointer) || local == null ||
                local.Value.X < 0 || local.Value.X > tree.Bounds.Width) return;
            var cell = tree.Children.FirstOrDefault(c => c.Bounds.Contains(local.Value));
            var row = cell?.TranslatePoint(default, scroll) ?? pointer;
            double y = row.Y, height = cell?.Bounds.Height ?? 2;
            double indent = 3;
            string title = "移到场景根节点";
            var target = new TreeDestination(null);
            if (cell?.Tag is Guid id)
            {
                var node = press.Scene.Items.First(n => n.Id == id);
                double d = pointer.Y - y;
                if (d < 5 || d >= height - 5)
                {
                    bool after = d >= height - 5;
                    target = new(node.Parent, node.Id, after);
                    title = after ? $"排在「{node.Name}」之后" : $"排在「{node.Name}」之前";
                    y += after ? height - 1 : -1;
                    height = 2;
                    if (cell is Border { Child: Grid rowGrid }) indent = rowGrid.Children[1].Bounds.X;
                }
                else
                {
                    target = new(node.Id);
                    title = $"移到「{node.Name}」下";
                }
            }
            else if (cell == null) y = tree.TranslatePoint(new Point(0, tree.Bounds.Height), scroll)?.Y ?? y;
            bool self = cell?.Tag is Guid targetId && invalid!.Contains(targetId);
            bool rootOnly = target.Parent.HasValue && view.Selection.Any(i =>
                project.Module.Prefabs.Any(p => p.Kind == press.Scene.Items[i].Kind && p.RootOnly));
            if (!self && !rootOnly) drop = target;
            var color = drop == null ? "F18A82" : "81C0FF";
            dropGuide.Background = Ink(height <= 2 ? color : "36" + color);
            dropGuide.BorderBrush = Ink(color);
            dropGuide.BorderThickness = new(1);
            dropGuide.Margin = new(indent, Math.Max(0, y), 0, 0);
            dropGuide.Height = height;
            dropGuide.Width = Math.Max(0, tree.Bounds.Width - indent - 2);
            dropText.Text = self ? "不能移入自身或后代" : rootOnly ? "对象只能位于根节点" : title;
            dropText.Foreground = Ink(drop == null ? color : White);
            hint.MaxWidth = Math.Max(0, tree.Bounds.Width - 12);
            hint.Margin = new(6, y < 34 ? Math.Max(0, y + height + 4) : y - 30, 0, 0);
            hint.IsVisible = dropGuide.IsVisible = true;
        }
        autoScroll.Tick += (_, _) =>
        {
            if (pressedRow == null || !movingRows || !new Rect(scroll.Bounds.Size).Contains(pointer)) return;
            double delta = pointer.Y < 16 ? -21 : pointer.Y > scroll.Bounds.Height - 16 ? 21 : 0;
            if (delta == 0) return;
            scroll.Offset = new Vector(0, scroll.Offset.Y + delta);
            Dispatcher.UIThread.Post(Preview, DispatcherPriority.Loaded);
        };
        scroll.PointerMoved += (_, e) =>
        {
            if (pressedRow is not { } press || e.Pointer != press.Pointer) return;
            if (!ReferenceEquals(press.Scene, view.Scene) || view.Game != null) { Cancel(); return; }
            pointer = e.GetPosition(scroll);
            if (!movingRows && double.Hypot(pointer.X - press.Start.X, pointer.Y - press.Start.Y) < 5) return;
            movingRows = true;
            invalid ??= BlockedParents(press.Scene, press.Ids);
            autoScroll.Start();
            Preview();
            e.Handled = true;
        };
        scroll.PointerReleased += (_, e) =>
        {
            if (pressedRow is not { } press || e.Pointer != press.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
            e.Handled = true;
            var moved = movingRows;
            if (moved) { pointer = e.GetPosition(scroll); Preview(); }
            var destination = drop;
            Cancel();
            if (!ReferenceEquals(press.Scene, view.Scene) || view.Game != null) return;
            if (!moved && press.CollapseOnClick) Select([press.Index], false);
            if (moved && destination is { } target) CommitHierarchyMove(press.Scene, press.Ids, target);
        };
        scroll.PointerCaptureLost += (_, _) => Reset();
        scroll.DetachedFromVisualTree += (_, _) => Cancel();
        void Escape(object? sender, KeyEventArgs e)
        {
            if (pressedRow != null && e.Key == Key.Escape) { Cancel(); e.Handled = true; }
        }
        AddHandler(KeyDownEvent, Escape, RoutingStrategies.Tunnel);
        scroll.KeyDown += Escape;
    }
}
