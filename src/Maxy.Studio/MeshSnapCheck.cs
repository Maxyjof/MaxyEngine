using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Viewport
{
    internal void VerifyMeshSnap(Action<string> screenshot)
    {
        if (!prefabs.ContainsKey("Cube") || !Scene.Items.Any(n => n.Name == "海岸 · 一")) return;
        var saved = (Scene, Target, Pitch, Yaw, Distance, GameTab, Orthographic, Tool, meshMode, Move, Selection, Selected, ShowCompass);
        using var pointer = new Pointer(54, PointerType.Mouse, true);
        var root = TopLevel.GetTopLevel(this)!;
        Point Root(Point p) => this.TranslatePoint(p, root)!.Value;
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        void Press(Point point, KeyModifiers modifiers = KeyModifiers.None)
            => RaiseEvent(new PointerPressedEventArgs(this, pointer, root, Root(point), 0, left, modifiers, 1));
        void Drag(Point point)
            => RaiseEvent(new PointerEventArgs(PointerMovedEvent, this, pointer, root, Root(point), 0, left, KeyModifiers.None));
        void Release(Point point)
            => RaiseEvent(new PointerReleasedEventArgs(this, pointer, root, Root(point), 0, new(), KeyModifiers.None, MouseButton.Left));
        void Send(Key key, bool down = true)
            => RaiseEvent(new KeyEventArgs { RoutedEvent = down ? KeyDownEvent : KeyUpEvent, Key = key });
        static void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException("Mesh snap check failed: " + reason);
        }

        try
        {
            GameTab = Orthographic = ShowCompass = false;
            Tool = "移动";
            meshMode = MeshMode.None;
            Reset();
            int cube = Array.FindIndex(Scene.Items, n => n.Name == "海岸 · 一");
            int bench = Array.FindIndex(Scene.Items, n => n.Kind == "Bench");
            if (bench < 0) return;
            Selection = [];
            SelectMany?.Invoke([cube], false);
            root.UpdateLayout();
            var source = WorldVertices(cube).Select(v => v.Position).OrderBy(v => v.Y).ThenBy(v => v.X).First();
            var target = WorldVertices(bench).Select(v => v.Position).OrderByDescending(v => v.Y).ThenByDescending(v => v.X).First();
            Send(Key.V);
            Press(Screen(source));
            Check(snapDrag?.Mode == MeshMode.Vertex, "V press");
            Drag(Screen(target));
            Check(snapDrag?.Destination is { } v && Vector3.Distance(v, target) < .001f, "vertex target");
            Check(WorldVertices(cube).Any(v => Vector3.Distance(v.Position, target) < .001f), "world vertex coincidence");
            screenshot("vertex-snap");
            Send(Key.Escape);
            Send(Key.V, false);
            Check(Scene == saved.Scene && pointer.Captured == null, "escape rollback");
            Press(Screen(SceneCenter(cube)), KeyModifiers.Control | KeyModifiers.Shift);
            var seat = SceneCenter(bench) with { Y = target.Y };
            Drag(Screen(seat));
            Check(snapDrag?.Mode == MeshMode.Surface && MathF.Abs(WorldVertices(cube).Min(v => v.Position.Y) - target.Y) < .001f, "bench placement");
            screenshot("surface-snap");
            Send(Key.Escape);

            // Temporary synthetic geometry isolates a rotated, nonuniformly scaled parent.
            var parent = new Node("parent", "Cube", -2, Yaw: 33, Scale: 1.4f, ScaleY: .6f, ScaleZ: 1.3f);
            var child = new Node("child", "Cube", Y: 2) { Parent = parent.Id };
            var destination = new Node("target", "Cube", 2);
            Scene = new Document([parent, child, destination]);
            Selected = 1;
            Selection = [1];
            int commits = 0;
            Move = (items, end) => { Scene = Scene with { Items = items }; if (end) commits++; };
            Orthographic = true;
            Target = new Vector3(0, 1, 0);
            Pitch = 1.1f;
            Distance = 10;
            var press = Screen(SceneCenter(1));
            var top = WorldVertices(2).Max(v => v.Position.Y);
            var goal = Screen(new(2, top, 0));
            Press(press, KeyModifiers.Control | KeyModifiers.Shift);
            Check(snapDrag?.Mode == MeshMode.Surface, "Ctrl+Shift");
            Drag(goal);
            Check(snapDrag?.Destination is { } contact && Math.Abs(contact.Y - top) < .0001f, "top face");
            Release(goal);
            Check(commits == 1 && Math.Abs(WorldVertices(1).Min(v => v.Position.Y) - top) < .0001f, "surface support under parent");
            Scene = new Document([parent, child, destination]);
            Selection = [0, 1];
            Selected = 0;
            VertexSnap = true;
            source = WorldVertices(0)[0].Position;
            target = WorldVertices(2)[0].Position;
            Press(Screen(source));
            Check(snapDrag?.Moving[1] == true && affected.SequenceEqual([0]), "family exclusion");
            Drag(Screen(target));
            Release(Screen(target));
            Check(Scene.Items[1] == child && commits == 2, "child moved twice");
        }
        finally
        {
            if (snapDrag != null) CancelMeshDrag();
            ClearSnapHover();
            (Scene, Target, Pitch, Yaw, Distance, GameTab, Orthographic, Tool, meshMode, Move, Selection, Selected, ShowCompass) = saved;
            SelectMany?.Invoke(Selection.ToArray(), false);
            InvalidateVisual();
        }
    }
}
