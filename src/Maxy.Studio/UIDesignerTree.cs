using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class LayoutEditor
    {
        sealed record RowPress(IPointer Pointer, Button Row, Entry Source, Point Start)
        {
            internal bool Moving;
            internal Border? Marker;
        }

        RowPress? rowPress;

        static bool ContainsNode(UiNode node, UiNode target) =>
            ReferenceEquals(node, target) || node.Children.Any(child => ContainsNode(child, target));

        // The destination index is measured before removing the source.
        void MoveTo(Entry source, UiNode? parent, int index)
        {
            if ((parent == null) != (source.Node.Kind == UiKind.Panel) ||
                parent != null && (parent.Kind is not (UiKind.Panel or UiKind.Column or UiKind.Row or UiKind.Scroll) ||
                                    ContainsNode(source.Node, parent))) return;
            if (ReferenceEquals(source.Parent, parent))
            {
                if (index > source.Index) index--;
                if (index == source.Index) return;
            }

            UiNode[] Visit(UiNode? owner)
            {
                var items = (owner?.Children ?? document.Panels).ToList();
                if (ReferenceEquals(owner, source.Parent)) items.RemoveAt(source.Index);
                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    if (item.Children.Length != 0 || ReferenceEquals(item, parent))
                        items[i] = item with { Children = Visit(item) };
                }
                if (ReferenceEquals(owner, parent)) items.Insert(index, source.Node);
                return items.ToArray();
            }

            if (parent != null) collapsed.Remove(parent.Id);
            Change(document with { Panels = Visit(null) }, source.Node.Id);
        }

        void ClearMarker(RowPress press)
        {
            if (press.Marker == null) return;
            var item = (Entry)press.Marker.Tag!;
            press.Marker.Background = Ink(item.Node.Id == selected ? Blue : Body);
            press.Marker.Margin = default;
            press.Marker.BorderThickness = default;
            press.Marker.BorderBrush = null;
            press.Marker = null;
        }

        void CancelTreeDrag()
        {
            if (rowPress is not { } press) return;
            rowPress = null;
            ClearMarker(press);
            if (press.Pointer.Captured == press.Row) press.Pointer.Capture(null);
            if (press.Moving) Notify("已取消移动");
        }

        bool HandleTreeDragKey(KeyEventArgs e)
        {
            if (rowPress == null) return false;
            if (e.Key == Key.Escape) CancelTreeDrag();
            return e.Handled = true;
        }

        (UiNode? Parent, int Index)? Destination(RowPress press, Point point)
        {
            ClearMarker(press);
            var line = tree.Children.OfType<Border>().FirstOrDefault(b => b.Bounds.Contains(point));
            if (tree.FindAncestorOfType<ScrollViewer>() is { } scroll && tree.TranslatePoint(point, scroll) is { } local &&
                !new Rect(scroll.Bounds.Size).Contains(local)) line = null;
            if (line?.Tag is not Entry target)
            {
                Notify("拖到目标行上方或下方排序，拖到容器中央放入。Esc 取消");
                return null;
            }

            var y = (point.Y - line.Bounds.Y) / line.Bounds.Height;
            var inside = target.Node.Kind is UiKind.Panel or UiKind.Row or UiKind.Column or UiKind.Scroll &&
                         press.Source.Node.Kind != UiKind.Panel && y is >= .23 and <= .77;
            var parent = inside ? target.Node : target.Parent;
            if ((parent == null) != (press.Source.Node.Kind == UiKind.Panel) ||
                parent != null && (parent.TemplateId != null || ContainsNode(press.Source.Node, parent)))
            {
                Notify("面板只能在顶层，子控件不能移到顶层或自身内部。", true);
                return null;
            }
            press.Marker = line;
            if (inside)
            {
                line.Background = Ink("246051");
                Notify($"放入「{target.Node.Name}」末尾    ·    Esc 取消");
                return (parent, target.Node.Children.Length);
            }
            bool before = y < .5;
            line.BorderBrush = Ink(Mint);
            line.Margin = new(0, before ? -2 : 0, 0, before ? 0 : -2);
            line.BorderThickness = new(0, before ? 2 : 0, 0, before ? 0 : 2);
            Notify($"移到「{target.Node.Name}」{(before ? "之前" : "之后")}    ·    Esc 取消");
            return (parent, target.Index + (before ? 0 : 1));
        }

        async Task VerifyTreeDrag()
        {
            await Task.Delay(220);
            var top = TopLevel.GetTopLevel(tree) ?? throw new Exception("Designer tree is not mounted");
            var original = document;
            var held = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            using var pointer = new Pointer(72, PointerType.Mouse, true);
            Button RowById(string id) => tree.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, id));
            void Drop(string from, string to, double at)
            {
                var row = RowById(from);
                var target = RowById(to);
                var start = row.TranslatePoint(new Point(20, 12), top)!.Value;
                var end = target.TranslatePoint(new Point(20, target.Bounds.Height * at), top)!.Value;
                row.RaiseEvent(new PointerPressedEventArgs(row, pointer, top, start, 0, held, KeyModifiers.None, 1));
                row.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, row, pointer, top, end, 0, held, KeyModifiers.None));
                row.RaiseEvent(new PointerReleasedEventArgs(row, pointer, top, end, 0, new(), KeyModifiers.None, MouseButton.Left));
            }
            Drop("mission", "objective", .5);
            if (!ReferenceEquals(original, document)) throw new Exception("Invalid nested panel accepted");
            Drop("progress", "settings", .5);
            if (document.Panels[1].Children[^1].Id != "progress" || document.Panels[0].Children.Length != 1)
                throw new Exception("Designer tree did not reparent control");
            History(undo, redo);
            History(redo, undo);
            if (Current()?.Parent?.Id != "settings") throw new Exception("Tree move redo failed");
            History(undo, redo);
            await Task.Delay(180);
            Drop("progress", "objective", .1);
            if (document.Panels[0].Children[0].Id != "progress") throw new Exception("Tree sibling reorder failed");
            History(undo, redo);
            if (!ReferenceEquals(document, original)) throw new Exception("Tree undo failed");
        }

        void BindTreeDrag(Border line, Button row, Entry item)
        {
            line.Tag = item;
            row.Tag = item.Node.Id;
            row.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (interactive || rowPress != null || !e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
                row.Focus();
                if (line.Parent != tree) return;
                rowPress = new(e.Pointer, row, item, e.GetPosition(tree));
                e.Pointer.Capture(row);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
            row.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
            {
                if (rowPress is not { } p || p.Pointer != e.Pointer || p.Row != row) return;
                var point = e.GetPosition(tree);
                if (!p.Moving && Math.Abs(point.X - p.Start.X) < 5 && Math.Abs(point.Y - p.Start.Y) < 5) return;
                p.Moving = true;
                Destination(p, point);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
            row.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
            {
                if (rowPress is not { } p || p.Pointer != e.Pointer || p.Row != row) return;
                e.Handled = true;
                var point = e.GetPosition(tree);
                var destination = p.Moving ? Destination(p, point) : null;
                rowPress = null;
                ClearMarker(p);
                e.Pointer.Capture(null);
                if (!p.Moving && line.Bounds.Contains(point)) Select(item.Node.Id);
                else if (destination is { } slot) MoveTo(item, slot.Parent, slot.Index);
            }, RoutingStrategies.Tunnel);
            row.PointerCaptureLost += (_, _) => { if (rowPress?.Row == row) CancelTreeDrag(); };
        }
    }
}
