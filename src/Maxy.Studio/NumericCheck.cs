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
    static void VerifyExpressions()
    {
        var pixels = new TextBox();
        var resolution = new DraftNumber(pixels);
        resolution.Reset(1920);
        pixels.Text = "/=2";
        if (!resolution.TryInt(out var width) || width != 960 || !resolution.TryInt(out var unchanged) || unchanged != width)
            throw new Exception("Resolution draft changed twice");
        pixels.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        pixels.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        if (pixels.Text != "960") throw new Exception("Resolution commit");
        pixels.Text = "4/3";
        if (resolution.TryInt(out _)) throw new Exception("Fractional resolution");
        pixels.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        if (pixels.Text != "960") throw new Exception("Resolution cancel");
        foreach (var (input, result) in new (string, double)[]
        {
            ("1920/2", 960), ("360/8", 45), ("2+3*4", 14), ("(10+5)*2", 30),
            ("2^8", 256), ("sqrt(144)", 12), ("pi*2", Math.Tau), ("sin(pi/2)", 1),
            ("+=20", 120), ("-=15", 85), ("*=1.5", 150), ("/=2", 50),
            ("x/2 + 1", 51), ("-2^2", -4), ("2^3^2", 512), ("2^-3", .125),
            ("max(.5, min(1e2,5))", 5), ("deg(π)", 180), ("cos(rad(60))", .5),
            ("  7 % 5 × 3 ÷ 2  ", 3), ("round(-2.5)", -3), ("(1+2) * -3", -9)
        })
            if (!NumericExpression.TryDouble(input, 100, out double value) || Math.Abs(result - value) > 1e-10)
                throw new Exception("Numerical expression failed: " + input);
        foreach (string input in new[] { "", "x+", "1/0", "1e999", "1/(1/0)", "sqrt(-1)^0", "NaN", "1e3e2",
            "2(3)", "sin(1,2)", "1 + 3)", "max(,3)", "x=1", "Random()", "a.b", new string('-', 70) + "1",
            new string('0', 513) })
            if (NumericExpression.TryDouble(input, 100, out _)) throw new Exception("Expression accepted: " + input);
        if (NumericExpression.TryInt("1/2", 1, out _) || NumericExpression.TryInt("2^31", 1, out _) ||
            !NumericExpression.TryInt("960*2", 0, out width) || width != 1920 ||
            NumericExpression.TryFloat("1e40", 0, out _)) throw new Exception("Expression type bounds");
    }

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

        VerifyExpressions();
        int baseline = undo.Count;
        Select([0], false);
        await Task.Delay(50);
        Drag("Position.X", true);
        Check(undo.Count == baseline && view.Scene == saved, "Esc restores the gesture");
        Select(Enumerable.Range(0, Math.Min(saved.Items.Length, 2)).ToArray(), false);
        await Task.Delay(50);
        var relative = Find<TextBox>("Position.X");
        relative.Text = "+=5/2";
        await Task.Delay(100);
        screenshot("expression-multi");
        relative.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        relative.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        Check(undo.Count == baseline + 1, "relative expression applied once");
        foreach (var i in view.Selection)
            Check(Math.Abs(view.Scene.Items[i].X - saved.Items[i].X - 2.5f) < .0001f, "per-object expression");
        Restore(undo, redo);
        Check(view.Scene == saved, "expression undo");
        var invalid = Find<TextBox>("Position.X");
        invalid.Text = "x / 0";
        invalid.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        Check(view.Scene == saved && undo.Count == baseline, "invalid expression changed scene");
        invalid.Text = "x * 2";
        invalid.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Check(view.Scene == saved && invalid.Text != "x * 2", "escape expression");
        await Task.Delay(60);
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
        var scale = Find<TextBox>("Scale.X");
        scale.Text = "*=0.9";
        scale.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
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
