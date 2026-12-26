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
        var grid = (view.GridUnit, view.AutoGrid, view.Distance);
        var modes = (view.VertexSnap, view.SurfaceSnap, view.ShowColliders, view.ShowFrustum, view.ShowCustomGizmos);
        var helpers = (view.Gizmos, view.ShowCompass, view.ShowOutline, view.ShowCenters, view.GridVisible);
        T Find<T>(string tag) where T : Control =>
            scenePopup.GetVisualDescendants().OfType<T>().Single(x => Equals(x.Tag, tag));
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void ToggleField(string key, bool value)
        {
            var field = Find<CheckBox>(key);
            field.IsChecked = value;
            Click(field);
        }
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
            foreach (var label in scenePopup.GetVisualDescendants().OfType<TextBlock>())
                if (label.Tag is string key && key.EndsWith(".Label", StringComparison.Ordinal) && !HasHelp(label))
                    throw new Exception($"Missing {sheet} help on {key}");
        }
        try
        {
            await Open(SceneSheet.Camera);
            if (project.ModuleName == "Sandbox")
                await VerifyHelpPopup(Find<TextBlock>("近裁剪面.Label"), "远裁剪面", screenshot, "help-camera");
            var formula = Find<TextBox>("垂直视野");
            formula.Focus();
            formula.Text = "360 / 6";
            await Task.Delay(120);
            screenshot("expression-camera");
            formula.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            if (view.VerticalFov != 60 || formula.Text != "60") throw new Exception("Camera expression failed");
            Set("垂直视野", "-=5");
            Drag("垂直视野");
            Set("近裁剪面", "4");
            Set("远裁剪面", "2");
            if (view.VerticalFov != 60 || view.NearClip != 4 || view.FarClip != camera.FarClip)
                throw new Exception("View camera fields / drag failed");
            Set("近裁剪面", "0.05");
            Set("远裁剪面", "400");
            await Task.Delay(120);
            screenshot("scene-camera");

            await Open(SceneSheet.Grid);
            Set("固定间距", "0.5");
            await Task.Delay(150);
            if (view.AutoGrid || !view.GridVisible || view.GridSpacing != .5f) throw new Exception("Fixed grid failed");
            long draws = view.RenderedFrames;
            Set("固定间距", "1");
            await Task.Delay(160);
            if (draws == view.RenderedFrames) throw new Exception("Grid spacing did not invalidate viewport");
            ToggleField("自动密度", true);
            float near = view.GridSpacing;
            view.Distance *= 10;
            if (view.GridSpacing <= near) throw new Exception("Grid density did not adapt to zoom");
            view.Distance = grid.Distance;
            view.InvalidateVisual();
            await Task.Delay(150);
            screenshot("grid-density");

            await Open(SceneSheet.Snap);
            Click(snapButton);
            Set("移动.X", ".5");
            if (view.MoveSnap != new Vector3(.5f)) throw new Exception("Snap linked axes failed");
            Click(Find<Button>("link"));
            if (!HasHelp(Find<Button>("link"))) throw new Exception("Missing snap link help after toggle");
            Set("移动.Y", "/=2");
            Set("移动.Z", "1");
            Set("旋转", "360/12");
            Set("缩放", ".2");
            if (view.MoveSnap != new Vector3(.5f, .25f, 1) || view.RotateSnap != 30 || view.ScaleSnap != .2f || !view.SnapEnabled)
                throw new Exception("Snap independent axes failed");
            await Task.Delay(120);
            screenshot("scene-snap");
            ToggleField("顶点吸附", true);
            if (!view.VertexSnap || view.SurfaceSnap) throw new Exception("Vertex toggle failed");
            ToggleField("表面吸附", true);
            if (view.VertexSnap || !view.SurfaceSnap) throw new Exception("Surface toggle failed");
            ToggleField("表面吸附", false);

            await Open(SceneSheet.Gizmos);
            ToggleField("碰撞体", true);
            ToggleField("相机视锥", true);
            ToggleField("自定义 Gizmos", false);
            if (!view.ShowColliders || !view.ShowFrustum || view.ShowCustomGizmos) throw new Exception("Debug switches failed");
            ToggleField("相机视锥", false);
            ToggleField("自定义 Gizmos", true);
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
            (view.GridUnit, view.AutoGrid, view.Distance) = grid;
            (view.VertexSnap, view.SurfaceSnap, view.ShowColliders, view.ShowFrustum, view.ShowCustomGizmos) = modes;
            SetSceneGrid(view.GridVisible);
            SyncSceneToggles();
            view.InvalidateVisual();
        }
    }
}
