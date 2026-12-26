using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Debugging;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class LivePanel
    {
        readonly List<(Control Control, DebugField Field)> controls = [];
        Guid inspected;
        bool setting;

        void Inspect()
        {
            if (current == null) return;
            var obj = current.Objects.FirstOrDefault(o => o.Id == selected);
            var data = obj?.Components.SelectMany(c => c.Fields).ToArray() ?? [];
            setting = true;
            try
            {
                if (inspected != selected || !controls.Select(c => (c.Field.Key, c.Field.ReadOnly, c.Field.Type))
                    .SequenceEqual(data.Select(f => (f.Key, f.ReadOnly, f.Type))))
                {
                    inspected = selected;
                    foreach (var b in items.Children.OfType<Button>())
                        b.Background = Ink(Equals(b.Tag, selected) ? Blue : "27282B");
                    fields.Children.Clear();
                    controls.Clear();
                    selection.Text = obj == null ? "检查器" : "检查器    /    " + obj.Name;
                    if (obj == null) return;
                    foreach (var component in obj.Components)
                    {
                        fields.Children.Add(Box(Label(component.Name, White, 12, true), "393B40", 6));
                        foreach (var field in component.Fields)
                        {
                            var input = MakeControl(obj.Id, field);
                            var name = Label(field.Label, field.ReadOnly ? Gray : White, 12);
                            name.TextTrimming = TextTrimming.CharacterEllipsis;
                            Describe(name, field.Key + (field.ReadOnly ? "  ·  只读" : ""));
                            var row = Columns("42*,58*", name, input);
                            row.Margin = new(12, 3);
                            fields.Children.Add(row);
                            controls.Add((input, field));
                        }
                    }
                }
                for (int i = 0; i < data.Length; i++)
                {
                    var control = controls[i].Control;
                    controls[i] = (control, data[i]);
                    if (control is CheckBox box) box.IsChecked = data[i].Value.GetBoolean();
                    if (control is TextBox input && (!input.IsFocused || input.IsReadOnly) && input.Text != data[i].Value.ToString())
                        input.Text = data[i].Value.ToString();
                }
            }
            finally { setting = false; }
        }

        Control MakeControl(Guid id, DebugField field)
        {
            if (field.Type == "bool")
            {
                var check = new CheckBox { IsEnabled = !field.ReadOnly, MinHeight = 22, Height = 22 };
                check.Click += (_, _) =>
                {
                    if (!setting && !field.ReadOnly)
                        _ = Change((c,t) => c.EditAsync(id, field.Key, check.IsChecked == true, t));
                };
                return check;
            }

            var input = Input("");
            input.IsReadOnly = field.ReadOnly || field.Type != "number";
            if (input.IsReadOnly)
            {
                input.Foreground = Ink(Mint);
                Describe(input, "播放器提供的只读数据。");
                return input;
            }
            Describe(input, $"{NumericExpression.Hint}  范围 {field.Min} – {field.Max}");
            string original = "";
            input.GotFocus += (_, _) => original = input.Text ?? "";
            input.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Escape or Key.Enter)) return;
                if (e.Key == Key.Escape) input.Text = original;
                search.Focus();
                e.Handled = true;
            };
            input.LostFocus += (_, _) =>
            {
                if (setting || input.Text == original || client == null || selected != id) return;
                if (!NumericExpression.TryFloat(original, 0, out float initial) ||
                    !NumericExpression.TryFloat(input.Text, initial, out float value) || value < field.Min || value > field.Max)
                {
                    input.Text = original;
                    Notice($"请输入 {field.Min} 到 {field.Max} 之间的有效数值。", true);
                    return;
                }
                _ = Change((c,t) => c.EditAsync(id, field.Key, value, t));
            };
            return input;
        }
    }

    sealed class LivePlot : Control
    {
        readonly Queue<double> samples = new();
        public void Reset() { samples.Clear(); InvalidateVisual(); }
        public void Push(double fps)
        {
            if (samples.Count >= 120) samples.Dequeue();
            samples.Enqueue(fps);
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            context.DrawRectangle(Ink("212226"), null, new Rect(Bounds.Size));
            var grid = new Pen(Ink("373A41"));
            var line = new Pen(Ink("79D5B3"), 1.7);
            double w = Bounds.Width - 30, h = Bounds.Height - 24;
            if (w < 20 || h < 20) return;
            double upper = Math.Max(90, 30 * Math.Ceiling(samples.DefaultIfEmpty(0).Max() / 30));
            for (int i = 0; i <= 8; i++)
            {
                double x = 26 + i * w / 8;
                context.DrawLine(grid, new(x, 12), new(x, 12 + h));
            }
            for (int i = 0; i <= 3; i++)
            {
                double y = 12 + h * i / 3;
                context.DrawLine(grid, new(26, y), new(26 + w, y));
                context.DrawText(new FormattedText((upper * (3 - i) / 3).ToString("0"),
                    System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 10, Ink(Gray)), new(4, y - 7));
            }
            int sample = 0;
            Point? previous = null;
            foreach (double value in samples)
            {
                var p = new Point(26 + sample++ * w / Math.Max(15, samples.Count - 1), 12 + h * (1 - value / upper));
                if (previous is Point from) context.DrawLine(line, from, p);
                previous = p;
            }
        }
    }
}
