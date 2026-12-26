using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class Viewport
{
    internal void VerifyRightClick()
    {
        var previous = (SceneContext, Orthographic, Yaw, Pitch, Target, FlySpeed, GameTab, Distance);
        int requested = 0;
        var point = new Point(Bounds.Width * .5, Bounds.Height * .5);
        using var pointer = new Pointer(72, PointerType.Mouse, true);
        var right = new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed);
        void Press(KeyModifiers keys = KeyModifiers.None)
            => RaiseEvent(new PointerPressedEventArgs(this, pointer, this, point, 0, right, keys, 1));
        void Release() => RaiseEvent(new PointerReleasedEventArgs(this, pointer, this, point, 0, new(), KeyModifiers.None, MouseButton.Right));
        try
        {
            SceneContext = (_, _) => requested++;
            GameTab = Orthographic = false;
            Press();
            Release();
            if (requested != 1) throw new Exception("Short right click did not open scene context");
            Press();
            RaiseEvent(new PointerEventArgs(PointerMovedEvent, this, pointer, this, point + new Point(9, 0), 0, right, KeyModifiers.None));
            Release();
            Press();
            RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.W });
            Release();
            Press();
            RaiseEvent(new PointerWheelEventArgs(this, pointer, this, point, 0, right, KeyModifiers.None, new(0, 1)));
            Release();
            Press(KeyModifiers.Alt);
            Release();
            if (requested != 1) throw new Exception("Scene navigation opened an object menu");
        }
        finally
        {
            CancelNavigation();
            (SceneContext, Orthographic, Yaw, Pitch, Target, FlySpeed, GameTab, Distance) = previous;
            InvalidateVisual();
        }
    }
}

sealed partial class Studio
{
    async Task VerifyContextMenus(Action<string> screenshot)
    {
        view.VerifyRightClick();
        if (project.ModuleName != "Sandbox" || view.Scene.Items.Length < 2) return;
        await VerifyHierarchy(screenshot);
        static MenuItem Find(ContextMenu menu, string title) =>
            menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, title));
        static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        async Task Capture(ContextMenu menu, string name)
        {
            try
            {
                menu.Open(view);
                await Task.Delay(180);
                if (menu.Bounds.Width < 80 || menu.Bounds.Height < 40) throw new Exception("Empty object menu");
                using var bmp = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(menu.Bounds.Width), (int)Math.Ceiling(menu.Bounds.Height)));
                bmp.Render(menu);
                bmp.Save(Path.Combine(Program.Root, "Verification", project.ModuleName, name + ".png"), new PngBitmapEncoderOptions());
            }
            finally { menu.Close(); }
        }
        var original = view.Scene;
        var before = undo.Count;
        var selection = view.Selection.ToArray();
        int other = Array.FindIndex(original.Items, n => new LocalPose(n) != new LocalPose(original.Items[0]));
        try
        {
            Select([0], false);
            var menu = ObjectMenu(true);
            if (Find(menu, "粘贴局部变换").IsEnabled) throw new Exception("Empty transform clipboard");
            Click(Find(menu, "复制局部变换"));
            if (other > 0)
            {
                Select([other], false);
                var target = ObjectMenu(true);
                await Capture(target, "object-menu");
                Click(Find(target, "粘贴局部变换"));
                if (new LocalPose(view.Scene.Items[other]) != new LocalPose(original.Items[0]) ||
                    view.Scene.Items[other].Id != original.Items[other].Id || undo.Count != before + 1)
                    throw new Exception("Transform paste failed");
                Restore(undo, redo);
            }
            Select([0, 1], false);
            if (Find(ObjectMenu(true), "重命名").IsEnabled) throw new Exception("Rename enabled for multi-selection");
            Select([0], false);
            var button = inspector.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, "Section.变换"));
            var transform = ((Func<ContextMenu>)button.CommandParameter!)();
            await Capture(transform, "transform-menu");
            var child = Find(ObjectMenu(true), "添加子对象").Items.OfType<MenuItem>().First(item => item.IsEnabled);
            Click(child);
            if (view.Scene.Items.Length != original.Items.Length + 1 || view.Scene.Items[^1].Parent != original.Items[0].Id)
                throw new Exception("Context child parent link failed");
            await Task.Delay(130);
            screenshot("context-child");
            Restore(undo, redo);
            if (view.Scene != original || undo.Count != before) throw new Exception("Context undo failed");
        }
        finally
        {
            copiedPose = null;
            Select(selection, false);
        }
    }
}
