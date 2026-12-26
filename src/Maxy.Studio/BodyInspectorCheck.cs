using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifyBodyInspector(Action<string> screenshot)
    {
        if (view.Selected < 0 || Playback.VisualState(view.Scene, view.Game).Game is not IPhysicsDebug debug) return;
        var scene = view.Scene;
        var node = scene.Items[view.Selected];
        int count = debug.BodyCount(node.Id);
        if (count < 2 || !debug.ReadBody(node.Id, 0).CanEdit) return;
        UpdateBodyInspector();
        T Find<T>(string tag) where T : Control => inspector.GetVisualDescendants().OfType<T>().Single(c => Equals(c.Tag, tag));
        Find<ComboBox>("Body.Index").SelectedIndex = count - 1;
        var snapshot = debug.ReadBody(node.Id, count - 1);
        var other = debug.ReadBody(node.Id, 0);
        var oldTime = view.Time;
        void Set(string key, string value)
        {
            var input = Find<TextBox>(key);
            if (input.IsReadOnly || !paused) throw new Exception("Paused physics editor locked");
            input.Text = value;
            input.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        }
        var undoBody = Find<Button>("Body.Restore");
        var speed = snapshot.Velocity.X > 0 ? "-2" : "2";
        Set("Body.1.X", speed + " * 3/3");
        if (!undoBody.IsEnabled || debug.ReadBody(node.Id, count - 1).Velocity.X != float.Parse(speed) ||
            debug.ReadBody(node.Id, 0) != other) throw new Exception("Single-body adjustment failed");
        await Task.Delay(150);
        screenshot("physics-inspector");
        if (!view.BodyMarkerVisible) throw new Exception("Missing monitored body marker");
        undoBody.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (debug.ReadBody(node.Id, count - 1) != snapshot || undoBody.IsEnabled || !ReferenceEquals(scene, view.Scene) ||
            oldTime != view.Time) throw new Exception("Single-body restore failed");
    }
}
