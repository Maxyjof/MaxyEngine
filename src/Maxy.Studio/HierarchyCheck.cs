using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifyHierarchy(Action<string> screenshot)
    {
        static void Check(bool ok, string stage)
        {
            if (!ok) throw new Exception("Hierarchy: " + stage);
        }
        static void MustReject(Action action)
        {
            try { action(); } catch (InvalidDataException) { return; }
            throw new Exception("Hierarchy accepted an invalid move");
        }
        var origin = new Node("Parent", "Cube", 4, Yaw: 18, Scale: 1.4f);
        var first = new Node("First", "Cube", -2, Pitch: 90, Roll: 65) { Parent = origin.Id };
        var secondNode = new Node("Second", "Cube", 3, Yaw: 20);
        var target = new Node("Target", "Cube", 3, 2, 4, 45, .8f, Pitch: 25);
        var test = new Document([first, origin, secondNode, target]);
        var changed = HierarchyEdit.Move(test, [secondNode.Id, first.Id, origin.Id], target.Id);
        Check(changed.Items.Single(n => n.Id == first.Id).Parent == origin.Id, "nested selection");
        Check(changed.Items.Where(n => n.Parent == target.Id).Select(n => n.Id).SequenceEqual([origin.Id, secondNode.Id]), "tree order");
        var pole = HierarchyEdit.Move(test, [first.Id], null);
        Check(Math.Abs(pole.Items[^1].Pitch - 90) < .001f, "vertical pole");
        MustReject(() => HierarchyEdit.Move(test, [origin.Id], first.Id));
        MustReject(() => HierarchyEdit.Move(test, [origin.Id], target.Id, secondNode.Id));
        var stretched = new Document([origin with { ScaleZ = 2 }, secondNode]);
        MustReject(() => HierarchyEdit.Move(stretched, [secondNode.Id], origin.Id));

        var scene = view.Scene;
        if (!tree.IsEffectivelyVisible || scene.Items.Length < 3) return;
        var selection = view.Selection.ToArray();
        var previousAnchor = selectionAnchor;
        var before = undo.Count;
        var roots = scene.Items.Where(n => n.Parent == null).Take(3).ToArray();
        if (roots.Length < 3) return;
        var moving = roots.Take(2).Select(n => n.Id).ToArray();
        var parent = roots[2];
        using var pointer = new Pointer(73, PointerType.Mouse, true);
        var held = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        Control RowOf(Guid id) => tree.Children.First(c => Equals(c.Tag, id));
        Point Center(Control row) => row.TranslatePoint(new Rect(row.Bounds.Size).Center, this)!.Value;
        void Start(Guid id, Point to)
        {
            var row = RowOf(id);
            row.RaiseEvent(new PointerPressedEventArgs(row, pointer, this, Center(row), 0, held, KeyModifiers.None, 1));
            hierarchyScroll.RaiseEvent(new PointerEventArgs(PointerMovedEvent, hierarchyScroll, pointer, this, to, 0, held, KeyModifiers.None));
            Check(dropGuide.IsVisible, "drop preview");
        }
        void Release(Point p) => hierarchyScroll.RaiseEvent(new PointerReleasedEventArgs(hierarchyScroll, pointer,
            this, p, 0, new(), KeyModifiers.None, MouseButton.Left));
        try
        {
            Select(moving.Select(id => Array.FindIndex(scene.Items, n => n.Id == id)).ToArray(), false);
            await Task.Delay(150);
            var to = Center(RowOf(parent.Id));
            Start(moving[0], to);
            await Task.Delay(130);
            screenshot("hierarchy-drop");
            Release(to);
            Check(undo.Count == before + 1 && view.Selection.Count == 2, "single edit");
            foreach (var id in moving)
            {
                var n = view.Scene.Items.Single(item => item.Id == id);
                var old = scene.Items.Single(item => item.Id == id);
                var currentWorld = view.Scene.Matrix(n);
                var originalWorld = scene.Matrix(old);
                Check(n.Parent == parent.Id && System.Numerics.Vector3.Distance(currentWorld.Translation, originalWorld.Translation) < .0001f,
                    "parent or world offset");
            }
            await Task.Delay(150);
            screenshot("hierarchy-moved");
            var clear = ObjectMenu(true).Items.OfType<MenuItem>().Single(item => Equals(item.Header, "解除父级"));
            clear.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(view.Selection.All(i => view.Scene.Items[i].Parent == null), "context detach");
            Restore(undo, redo);
            Restore(undo, redo);
            Check(view.Scene == scene && undo.Count == before, "undo");
            Select([Array.IndexOf(scene.Items, parent)], false);
            await Task.Delay(150);
            var top = RowOf(moving[0]);
            var edge = top.TranslatePoint(new Point(56, 2), this)!.Value;
            Start(parent.Id, edge);
            Release(edge);
            Check(view.Scene.Items.First(n => n.Parent == null).Id == parent.Id, "sibling insertion");
            Restore(undo, redo);
            Check(view.Scene == scene && undo.Count == before, "sibling undo");
        }
        finally
        {
            if (pointer.Captured != null) pointer.Capture(null);
            selectionAnchor = previousAnchor;
            Select(selection, false);
        }
    }
}
