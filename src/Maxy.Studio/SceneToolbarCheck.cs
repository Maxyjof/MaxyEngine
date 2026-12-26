using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Tests edit only view state. Always restore the user's camera and snap increments.
    async Task VerifySceneToolbar(Action<string> screenshot)
    {
        var camera = (view.VerticalFov, view.NearClip, view.FarClip, view.FlySpeed, view.LookSensitivity, view.Target);
        var snap = (view.MoveSnap, view.RotateSnap, view.ScaleSnap, view.SnapEnabled, linkSnap);
        var helpers = (view.Gizmos, view.ShowCompass, view.ShowOutline, view.ShowCenters, view.GridVisible);
        T Find<T>(string tag) where T : Control =>
            scenePopup.GetVisualDescendants().OfType<T>().Single(x => Equals(x.Tag, tag));
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Set(string key, string text)
        {
            var input = Find<TextBox>(key);
            input.Text = text;
            input.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        }
        void Drag(string key)
        {
            var label = Find<TextBlock>(key + ".Label");
            using var pointer = new Pointer(45, PointerType.Mouse, true);
            var held = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var a = label.TranslatePoint(new Point(2, 2), this)!.Value;
            var b = a + new Point(20, 0);
            label.RaiseEvent(new PointerPressedEventArgs(label, pointer, this, a, 0, held, KeyModifiers.None, 1));
            label.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, label, pointer, this, b, 0, held, KeyModifiers.None));
            label.RaiseEvent(new PointerReleasedEventArgs(label, pointer, this, b, 0, new(), KeyModifiers.None, MouseButton.Left));
        }
        async Task Open(SceneSheet sheet)
        {
            Click(sheetButtons[sheet]);
            await Task.Delay(130);
            if (openSheet != sheet || scenePopup.Bounds.Height < 100) throw new Exception($"Scene toolbar failed to open {sheet}");
        }
        try
        {
            await Open(SceneSheet.Camera);
            Set("垂直视野", "55");
            Drag("垂直视野");
            Set("近裁剪面", "4");
            Set("远裁剪面", "2");
            if (view.VerticalFov != 60 || view.NearClip != 4 || view.FarClip != camera.FarClip)
                throw new Exception("View camera fields / drag failed");
            Set("近裁剪面", "0.05");
            Set("远裁剪面", "400");
            await Task.Delay(120);
            screenshot("scene-camera");

            await Open(SceneSheet.Snap);
            Click(snapButton);
            Set("移动.X", ".5");
            if (view.MoveSnap != new Vector3(.5f)) throw new Exception("Snap linked axes failed");
            Click(Find<Button>("link"));
            Set("移动.Y", ".25");
            Set("移动.Z", "1");
            Set("旋转", "30");
            Set("缩放", ".2");
            if (view.MoveSnap != new Vector3(.5f, .25f, 1) || view.RotateSnap != 30 || view.ScaleSnap != .2f || !view.SnapEnabled)
                throw new Exception("Snap independent axes failed");
            await Task.Delay(120);
            screenshot("scene-snap");

            await Open(SceneSheet.Gizmos);
            var centers = Find<CheckBox>("对象中心");
            centers.IsChecked = true;
            Click(centers);
            if (!view.ShowCenters) throw new Exception("Gizmo toggle failed");
            await Task.Delay(120);
            screenshot("scene-gizmos");
        }
        finally
        {
            CloseScenePopup();
            (view.VerticalFov, view.NearClip, view.FarClip, view.FlySpeed, view.LookSensitivity, view.Target) = camera;
            (view.MoveSnap, view.RotateSnap, view.ScaleSnap, view.SnapEnabled, linkSnap) = snap;
            (view.Gizmos, view.ShowCompass, view.ShowOutline, view.ShowCenters, view.GridVisible) = helpers;
            SyncSceneToggles();
            view.InvalidateVisual();
        }
    }
}
