using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    internal const string LinkIcon = "M8 5H6A5 5 0 0 0 6 15H8 M12 5H14A5 5 0 0 1 14 15H12 M5 10H15";
    internal const string UnlinkIcon = "M6 5H5A5 5 0 0 0 5 15H7 M13 5H15A5 5 0 0 1 15 15H14 M12 2L8 18";

    internal static Button ProportionButton(Func<bool> read, Action<bool> set, string hint = "等比缩放")
    {
        var button = Btn("", () => { });
        button.Width = 20;
        button.Height = 20;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.MinHeight = button.MinWidth = 0;
        button.Padding = default;
        button.Focusable = true;
        button.BorderThickness = new Thickness(0);
        void Paint()
        {
            bool linked = read();
            button.Background = linked ? Ink("3B648A") : Brushes.Transparent;
            button.Content = VectorIcon(linked ? LinkIcon : UnlinkIcon, linked ? White : Gray, 12);
            Describe(button, hint + (linked ? "已开启，点击解除" : "已关闭，点击锁定"));
        }
        button.Click += (_, _) => { set(!read()); Paint(); };
        Paint();
        return button;
    }

    // One captured gesture can produce many previews but just one history entry.
    // Accumulate each segment separately so hitting a modifier cannot jump the value.
    static void Scrub(Control label, TextBox input, float step, Action start, Action<float> update,
        Action<bool> finish, string hint)
    {
        label.Cursor = new Cursor(StandardCursorType.SizeWestEast);
        label.Focusable = true;
        KeyboardNavigation.SetIsTabStop(label, false);
        label.IsEnabled = input.IsEnabled && !input.IsReadOnly;
        if (label is TextBlock text) text.Background = Brushes.Transparent;
        ToolTip.SetTip(label, hint + "  ·  左右拖动，Shift 加速，Ctrl 微调，Esc 取消");
        IPointer? pointer = null;
        double previous = 0, distance = 0;
        bool moved = false;
        void End(bool cancel)
        {
            if (pointer == null) return;
            var captured = pointer;
            pointer = null;
            if (ReferenceEquals(captured.Captured, label)) captured.Capture(null);
            if (moved) finish(cancel);
            else if (!cancel) { input.Focus(); input.SelectAll(); }
        }
        label.PointerPressed += (_, e) =>
        {
            ToolTip.SetIsOpen(label, false);
            if (pointer != null || !input.IsEffectivelyEnabled || !e.GetCurrentPoint(label).Properties.IsLeftButtonPressed) return;
            label.Focus();
            previous = e.GetPosition(null).X;
            distance = 0;
            moved = false;
            pointer = e.Pointer;
            pointer.Capture(label);
            e.Handled = true;
        };
        label.PointerMoved += (_, e) =>
        {
            if (pointer != e.Pointer) return;
            double x = e.GetPosition(null).X;
            double dx = x - previous;
            if (!moved && Math.Abs(dx) < 2) return;
            if (!moved) { moved = true; start(); }
            previous = x;
            double sensitivity = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? .1 :
                e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
            distance += dx * sensitivity;
            update((float)(distance * step));
            e.Handled = true;
        };
        label.PointerReleased += (_, e) =>
        {
            if (pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
            End(false);
            e.Handled = true;
        };
        label.PointerCaptureLost += (_, _) => End(true);
        label.KeyDown += (_, e) =>
        {
            if (pointer == null) return;
            e.Handled = true;
            if (e.Key == Key.Escape) End(true);
        };
    }

    internal static void BindNumberDrag(Control label, TextBox input, float step = .01f, float min = float.MinValue,
        float max = float.MaxValue, Action<float>? changed = null)
    {
        float origin = 0;
        bool valid = false;
        string? text = "";
        Scrub(label, input, step, () =>
        {
            text = input.Text;
            valid = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out origin) && float.IsFinite(origin);
        }, delta =>
        {
            if (!valid) return;
            float v = Math.Clamp(origin + delta, min, max);
            if (step == 1) v = MathF.Round(v);
            string next = FormatNumber(v);
            if (next == input.Text) return;
            input.Text = next;
            changed?.Invoke(v);
        }, cancel =>
        {
            if (!cancel || !valid) return;
            input.Text = text;
            changed?.Invoke(origin);
        }, "调整数值");
    }

    static string FormatNumber(float? value) => value?.ToString("R", CultureInfo.InvariantCulture) ?? "";

    TextBox NumericInput(Func<float?> read, Action<string> submit, Func<bool> current)
    {
        var field = InspectorInput(() => FormatNumber(read()), submit, current);
        field.PlaceholderText = "—";
        ToolTip.SetTip(field, NumericExpression.Hint + "  Enter 确认，Esc 取消。");
        return field;
    }

    // Evaluate each object against the same snapshot. Publish once, only if all results are valid.
    TextBox SelectionNumber(int[] indices, Func<bool> current, Action sync, Func<Node, float> read,
        Func<Node, float, Node> write, Control label, string hint, float step = .01f, bool enabled = true,
        float min = float.MinValue, float max = float.MaxValue, Action? refresh = null, Control? caption = null)
    {
        float? Read()
        {
            var items = view.Scene.Items;
            float v = read(items[indices[0]]);
            return indices.All(i => read(items[i]) == v) ? v : null;
        }
        Document? origin = null;
        void Apply(string? expression, float delta = 0)
        {
            if (!current()) return;
            var baseline = expression == null ? origin! : view.Scene;
            var items = baseline.Items.ToArray();
            try
            {
                foreach (int i in indices)
                {
                    var item = items[i];
                    float prior = read(item);
                    float value;
                    if (expression == null) value = Math.Clamp(prior + delta, min, max);
                    else if (!NumericExpression.TryFloat(expression, prior, out value))
                        throw new InvalidDataException($"{hint} · {NumericExpression.Error}");
                    else if (value < min || value > max)
                        throw new InvalidDataException($"{hint} · 有效范围为 {min}–{max}");
                    if (value != prior) items[i] = write(item, value);
                }
                Edit(baseline with { Items = items });
                sync();
                refresh?.Invoke();
            }
            catch (InvalidDataException ex) { Log(ex.Message, LogLevel.Warning); }
        }
        var input = NumericInput(Read, text => Apply(text), current);
        input.IsEnabled = enabled;
        if (!enabled) return input;
        void Start()
        {
            if (!current()) return;
            origin = view.Scene;
            BeginNumericEdit();
        }
        void Drag(float delta)
        {
            if (origin == null || !current()) return;
            applyingInspectorField = true;
            try { Apply(null, delta); input.Text = FormatNumber(Read()); }
            finally { applyingInspectorField = false; }
        }
        void Finish(bool cancel)
        {
            if (origin == null) return;
            origin = null;
            EndNumericEdit(cancel);
        }
        Scrub(label, input, step, Start, Drag, Finish, hint);
        if (caption != null) Scrub(caption, input, step, Start, Drag, Finish, hint);
        return input;
    }
}
