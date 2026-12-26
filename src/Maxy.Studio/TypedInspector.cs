using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    bool CanPasteTyped(string type, Dictionary<string, string> values)
    {
        var fields = Playback.TypedFields(project.Module, type);
        return values.All(p => fields.TryGetValue(p.Key, out var field) && field.IsValid(p.Value));
    }

    void TypedInspectorFields(Controls body, string type, int[] indices, Func<bool> current, Action sync)
    {
        foreach (var field in Playback.TypedFields(project.Module, type).Values)
        {
            var node = view.Scene.Items[indices[0]];

            var tag = type + "." + field.Name;
            var label = Label(field.Title, Gray, 12);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(label, $"{field.Title}   ·   {field.Kind}   {field.Unit}".Trim());
            string Read(Node n) => n.TypedValue(type, field);
            string? Common()
            {
                var nodes = view.Scene.Items;
                var first = Read(nodes[indices[0]]);
                return indices.All(i => Read(nodes[i]) == first) ? first : null;
            }
            void Set(string value)
            {
                if (!current() || !field.IsValid(value)) return;
                EditSelection(n => Read(n) == value ? n : n.WithTypedValue(type, field.Name, value));
                sync();
            }
            // A project can be opened for repair before a changed script has recompiled.
            // Do not feed obsolete serialized data into parsers or third-party drawers.
            if (indices.Any(i => !field.IsValid(Read(view.Scene.Items[i]))))
            {
                var reset = Btn("类型已更改 · 恢复默认值", () => Set(field.Default));
                reset.Height = 22;
                reset.Padding = new Thickness(4, 0);
                reset.Foreground = Ink("FFD084");
                Describe(reset, $"原值与 {field.Kind} 不兼容。点击恢复为 {field.Default}");
                body.Add(Columns("84,*", label, reset));
                continue;
            }
            if (indices.Length == 1 && DrawExtensionProperty(body, type, field.Name, node, current, sync)) continue;
            var value = Common();
            Control input;
            switch (field.Kind)
            {
                case FieldKind.Bool:
                    var toggle = new CheckBox
                    {
                        IsChecked = value == null ? null : bool.Parse(value),
                        MinWidth = 0, MinHeight = 0, Height = 22,
                        VerticalAlignment = VerticalAlignment.Center, Padding = default
                    };
                    CompactCheck(toggle, 16);
                    toggle.HorizontalAlignment = HorizontalAlignment.Left;
                    toggle.Click += (_, _) => Set(toggle.IsChecked == true ? "true" : "false");
                    input = toggle;
                    break;
                case FieldKind.Enum:
                    var choices = new ComboBox
                    {
                        ItemsSource = field.Choices, SelectedIndex = Array.IndexOf(field.Choices, value),
                        PlaceholderText = "—", MinHeight = 0, MinWidth = 0, Height = 22,
                        HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(5, 0),
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Background = Ink(Inset), BorderThickness = new Thickness(0)
                    };
                    choices.SelectionChanged += (_, _) =>
                    {
                        if (choices.SelectedItem is string next && next != Common()) Set(next);
                    };
                    input = choices;
                    break;
                case FieldKind.String:
                    var fieldText = InspectorInput(() => Common() ?? "", Set, current, preserveSpaces: true);
                    if (value == null) fieldText.PlaceholderText = "—";
                    input = fieldText;
                    break;
                case FieldKind.Int:
                    input = IntegerInput(indices, type, field, label, current, sync);
                    break;
                default:
                    input = VectorInput(indices, type, field, label, current, sync);
                    break;
            }
            input.Tag = tag;
            AutomationProperties.SetName(input, field.Title);
            if (field.Unit.Length == 0 || input is Grid) body.Add(Columns("84,*", label, input));
            else
            {
                var suffix = Label("  " + field.Unit, Gray, 11);
                suffix.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(suffix, field.Unit);
                body.Add(Columns("84,*,40", label, input, suffix));
            }
        }
    }

    // Keep Int32 values out of float paths, including for labels dragged past 2^24.
    TextBox IntegerInput(int[] indices, string type, TypedField field, TextBlock label, Func<bool> current, Action sync)
    {
        var culture = CultureInfo.InvariantCulture;
        int Read(Node node) => int.Parse(node.TypedValue(type, field), culture);
        string Display()
        {
            var items = view.Scene.Items;
            var first = Read(items[indices[0]]);
            return indices.All(i => Read(items[i]) == first) ? first.ToString(culture) : "";
        }
        Document? origin = null;
        void Apply(Document scene, string? expression, float drag)
        {
            if (!current()) return;
            var items = scene.Items.ToArray();
            foreach (int index in indices)
            {
                int initial = Read(items[index]);
                int value;
                if (expression == null) value = (int)Math.Clamp(initial + Math.Round((double)drag), int.MinValue, int.MaxValue);
                else if (!NumericExpression.TryInt(expression, initial, out value))
                {
                    Log(NumericExpression.Error + "  此字段需要整数。", LogLevel.Warning);
                    return;
                }
                if (initial != value) items[index] = items[index].WithTypedValue(type, field.Name, value.ToString(culture));
            }
            Edit(scene with { Items = items });
            sync();
        }
        var input = InspectorInput(Display, text => Apply(view.Scene, text, 0), current);
        input.PlaceholderText = "—";
        ToolTip.SetTip(input, NumericExpression.Hint + "  结果必须是整数。");
        Scrub(label, input, 1, () =>
        {
            if (!current()) return;
            origin = view.Scene;
            BeginNumericEdit();
        }, delta =>
        {
            if (origin == null || !current()) return;
            applyingInspectorField = true;
            try { Apply(origin, null, delta); input.Text = Display(); }
            finally { applyingInspectorField = false; }
        }, cancel =>
        {
            if (origin == null) return;
            origin = null;
            EndNumericEdit(cancel);
        }, field.Title);
        return input;
    }

    Grid VectorInput(int[] indices, string type, TypedField field, TextBlock caption, Func<bool> current, Action sync)
    {
        int dimension = field.Kind switch { FieldKind.Vector2 => 2, FieldKind.Vector3 => 3, _ => 4 };
        var axes = new Grid { ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("*", dimension))) };
        string[] colors = ["EE8E8A", "9DCB86", "87B9EF", "CBB5E8"];
        for (int i = 0; i < dimension; i++)
        {
            int axis = i;
            string name = "XYZW"[i].ToString();
            var letter = Label(name, colors[i], 11, true);
            letter.HorizontalAlignment = HorizontalAlignment.Center;
            var hint = $"{field.Title} {name}  {field.Unit}".Trim();
            var input = SelectionNumber(indices, current, sync,
                n => float.Parse(n.TypedValue(type, field).Split(',')[axis], CultureInfo.InvariantCulture),
                (n, v) =>
                {
                    var fields = n.TypedValue(type, field).Split(',');
                    fields[axis] = v.ToString("R", CultureInfo.InvariantCulture);
                    return n.WithTypedValue(type, field.Name, string.Join(',', fields));
                }, letter, hint, caption: axis == 0 ? caption : null);
            input.Tag = $"{type}.{field.Name}.{name}";
            AutomationProperties.SetName(input, hint);
            input.Padding = new Thickness(2, 0);
            Put(axes, Columns("14,*", letter, input), i);
        }
        return axes;
    }
}
