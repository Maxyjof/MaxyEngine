using System.Numerics;
using Avalonia;
using Avalonia.Input;

namespace Maxy.Studio;

sealed partial class Viewport
{
    // Exercise the same Avalonia routed events as the editor, without moving the system cursor.
    public void VerifyNavigation()
    {
        var saved = (Target, Yaw, Pitch, Distance, FlySpeed, Orthographic, GameTab, Tool);
        using var pointer = new Pointer(42, PointerType.Mouse, true);
        var a = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var b = new Point(a.X + 31, a.Y - 18);
        var right = new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed);
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var middle = new PointerPointProperties(RawInputModifiers.MiddleMouseButton, PointerUpdateKind.MiddleButtonPressed);
        void Press(PointerPointProperties props, KeyModifiers modifiers = KeyModifiers.None)
            => RaiseEvent(new PointerPressedEventArgs(this, pointer, this, a, 0, props, modifiers, 1));
        void MoveTo(PointerPointProperties props)
            => RaiseEvent(new PointerEventArgs(PointerMovedEvent, this, pointer, this, b, 0, props, KeyModifiers.None));
        void Release(MouseButton button)
            => RaiseEvent(new PointerReleasedEventArgs(this, pointer, this, b, 0, new(), KeyModifiers.None, button));
        void Check(bool state, string action)
        {
            if (!state) throw new InvalidOperationException("Scene navigation check failed: " + action);
        }
        try
        {
            GameTab = Orthographic = false;
            FlySpeed = 5;
            var eye = Target + SceneNavigation.Back(Yaw, Pitch) * EyeDistance;
            Press(right);
            MoveTo(right);
            Check(IsFlying && Yaw != saved.Yaw && Vector3.Distance(eye, Target + SceneNavigation.Back(Yaw, Pitch) * EyeDistance) < .001f, "look");
            RaiseEvent(new PointerWheelEventArgs(this, pointer, this, b, 0, right, KeyModifiers.None, new(0, 1)));
            Check(FlySpeed > 5 && Distance == saved.Distance, "wheel");
            var start = Target;
            var w = new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.W, KeyModifiers = KeyModifiers.Shift };
            RaiseEvent(w);
            MoveCamera(.05f);
            Check(w.Handled && Tool == saved.Tool && Math.Abs(Vector3.Distance(start, Target) - FlySpeed * .15f) < .001f, "W+Shift");
            Release(MouseButton.Right);
            Check(!IsFlying && flightKeys.Count == 0 && !flight.IsEnabled, "release");
            start = Target;
            float yaw = Yaw;
            Press(left, KeyModifiers.Alt);
            MoveTo(left);
            Release(MouseButton.Left);
            Check(Target == start && Yaw != yaw, "orbit");
            Press(middle);
            MoveTo(middle);
            Release(MouseButton.Middle);
            Check(Target != start, "pan");
            Distance = 10;
            Press(right, KeyModifiers.Alt);
            MoveTo(right);
            Release(MouseButton.Right);
            Check(Distance < 10, "zoom");
            Press(right);
            GameTab = true;
            Check(!IsFlying && pointer.Captured == null, "tab change");
        }
        finally
        {
            CancelNavigation();
            (Target, Yaw, Pitch, Distance, FlySpeed, Orthographic, GameTab, Tool) = saved;
            InvalidateVisual();
        }
    }
}
