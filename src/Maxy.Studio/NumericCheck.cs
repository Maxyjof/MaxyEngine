using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Use real routed events. Keep user geometry untouched, including in custom projects.
    async Task VerifyNumberDrag(Action<string> screenshot)
    {
        T Find<T>(string tag) where T : Control => inspector.GetVisualDescendants().OfType<T>().First(input => Equals(input.Tag, tag));
        static void Check(bool truth, string what)
        {
            if (!truth) throw new InvalidOperationException("Numeric inspector check failed: " + what);
        }
        void Drag(string tag, bool cancel)
        {
            var label = Find<TextBlock>(tag + ".Label");
            using var pointer = new Pointer(62, PointerType.Mouse, true);
            var held = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var initial = label.TranslatePoint(new Point(2, 4), this)!.Value;
            label.RaiseEvent(new PointerPressedEventArgs(label, pointer, this, initial, 0, held, KeyModifiers.None, 1));
            void Move(double x, KeyModifiers mods = KeyModifiers.None) =>
                label.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, label, pointer, this,
                    initial + new Avalonia.Vector(x, 0), 0, held, mods));
            Move(5);
            Move(15, KeyModifiers.Control);
            Move(16, KeyModifiers.Shift);
            if (cancel)
                label.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            else
                label.RaiseEvent(new PointerReleasedEventArgs(label, pointer, this, initial, 0, new(), KeyModifiers.None, MouseButton.Left));
        }

        int baseline = undo.Count;
        Select([0], false);
        await Task.Delay(50);
        Drag("Position.X", true);
        Check(undo.Count == baseline && view.Scene == saved, "Esc restores the gesture");
        Select(Enumerable.Range(0, Math.Min(saved.Items.Length, 2)).ToArray(), false);
        await Task.Delay(50);
        Drag("Position.X", false);
        Check(undo.Count == baseline + 1, "one history entry");
        foreach (var i in view.Selection)
            Check(Math.Abs(view.Scene.Items[i].X - saved.Items[i].X - .16f) < .0001f, "relative drag with modifiers");
        Restore(undo, redo);
        Check(view.Scene == saved, "multi drag undo");
        var index = Array.FindIndex(saved.Items, n =>
        {
            var def = project.Module.Prefabs.First(p => p.Kind == n.Kind);
            return !def.FixedSize && n.Scaling.Y > def.MinScale * 1.5f && n.Scaling.X > def.MinScale * 1.5f &&
                n.Scaling.Z > def.MinScale * 1.5f;
        });
        if (index < 0) return;
        int crate = Array.FindIndex(saved.Items, n => n.Name == "Port C2");
        if (crate >= 0 && saved.Items[crate].Scaling == Vector3.One && saved.Items[crate].Kind == "Amber") index = crate;
        Select([index], false);
        void Type(string key, float v)
        {
            var field = Find<TextBox>(key);
            field.Text = FormatNumber(v);
            field.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        }
        var original = saved.Items[index].Scaling;
        var expected = original with { Y = original.Y * .8f };
        Type("Scale.Y", expected.Y);
        Check(Vector3.Distance(view.Scene.Items[index].Scaling, expected) < .0001f, "independent Y");
        await Task.Delay(130);
        screenshot("transform-axis");
        Find<Button>("Scale.Lock").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Type("Scale.X", expected.X * .9f);
        Check(Vector3.Distance(view.Scene.Items[index].Scaling, expected * .9f) < .0001f, "linked proportions");
        Check(Math.Abs(float.Parse(Find<TextBox>("Scale.Y").Text!, CultureInfo.InvariantCulture) - expected.Y * .9f) < .0001f, "sibling display");
        await Task.Delay(130);
        screenshot("transform-link");
        Find<Button>("Scale.Lock").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Restore(undo, redo);
        Restore(undo, redo);
        Check(view.Scene == saved && baseline == undo.Count && !view.LinkScale, "undo edit and proportion lock");
    }
}
