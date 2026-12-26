using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Exercise the same controls used by the user. Any added behaviour belongs
    // to the fixture alone and never enters the project's history or file.
    async Task VerifyLiveEdits(Action<string> screenshot)
    {
        if (view.Scene.Items.Length == 0) return;
        var original = view.Scene;
        var selection = view.Selection.ToArray();
        int oldUndo = editUndo.Count, oldRedo = editRedo.Count;
        var target = Array.FindIndex(original.Items, n => project.Module.Fields(original, n).Any(f => f.Key == "MoveSpeed"));
        if (target < 0) return;
        var item = original.Items[target];
        var catalog = Playback.Catalog(project.Module);
        var script = catalog.FirstOrDefault(e => e.Value.ContainsKey("Speed"));
        if (script.Key != null && project.Module.Prefabs.Any(p => p.Kind == item.Kind && p.Scriptable))
        {
            var items = original.Items.ToArray();
            items[target] = item with { Components = new(item.Components) { [script.Key] = new(script.Value) } };
            view.Scene = original with { Items = items };
        }
        var fixture = view.Scene;
        try
        {
            Select([target], false);
            void Shortcut(KeyModifiers modifiers)
            {
                var ev = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.P, KeyModifiers = modifiers };
                view.RaiseEvent(ev);
                if (!ev.Handled) throw new Exception("Playback shortcut was ignored: " + modifiers);
            }
            Shortcut(KeyModifiers.Control);
            if (view.Game == null || !inspector.IsEnabled) throw new Exception("Play inspector unavailable: " + status.Text);
            var active = view.Game;
            Shortcut(KeyModifiers.Control | KeyModifiers.Shift);
            double time = view.Time;
            Shortcut(KeyModifiers.Control | KeyModifiers.Alt);
            if (!paused || view.Time <= time) throw new Exception("Playback shortcuts failed");
            void Set(string property, string value)
            {
                var input = inspector.GetVisualDescendants().OfType<TextBox>().First(t => Equals(t.Tag, property));
                if (!input.IsEffectivelyEnabled || input.IsReadOnly) throw new Exception("Play field locked: " + property);
                input.Text = value;
                input.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
            }
            var speed = project.Module.Fields(fixture, item).Single(f => f.Key == "MoveSpeed");
            var changed = speed.Read(item) == 6f ? 5f : 6f;
            Set("MoveSpeed", FormattableString.Invariant($"{changed}"));
            if (speed.Read(view.Scene.Items[target]) != changed) throw new Exception("Live field failed: " + status.Text);
            Restore(undo, redo);
            if (view.Scene != fixture) throw new Exception("Play undo failed");
            Restore(redo, undo);
            if (speed.Read(view.Scene.Items[target]) != changed) throw new Exception("Play redo failed");
            if (script.Key != null && fixture.Items[target].Components.ContainsKey(script.Key))
            {
                Set(script.Key + ".Speed", "3.25");
                if (view.Scene.Items[target].Components[script.Key]["Speed"] != 3.25f)
                    throw new Exception("Live script field failed: " + status.Text);
            }
            if (!paused || view.Game != active) throw new Exception("Editing replaced the running session");
            await Task.Delay(150);
            screenshot("play-inspector");
            Shortcut(KeyModifiers.Control);
            if (view.Scene != fixture || editUndo.Count != oldUndo || editRedo.Count != oldRedo ||
                playUndo.Count != 0 || playRedo.Count != 0) throw new Exception("Play edits leaked into edit mode");
        }
        finally
        {
            if (view.Game != null) ToggleSession();
            view.Scene = original;
            Select(selection, false);
        }
    }
}
