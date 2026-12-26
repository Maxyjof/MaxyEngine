using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed record ParameterTip(string Heading, string Explanation, string Hint);
    internal static void InstallHelp(Application app)
    {
        // Only materialize the visual tree while a hint is on screen.
        app.DataTemplates.Add(new FuncDataTemplate<ParameterTip>((data, _) =>
        {
            var box = new StackPanel { Spacing = 5, MaxWidth = 324, Margin = new Thickness(3) };
            void Line(string message, string color, bool bold = false)
            {
                if (message.Length == 0) return;
                var text = Label(message, color, 12, bold);
                text.TextWrapping = TextWrapping.Wrap;
                box.Children.Add(text);
            }
            Line(data!.Heading, "95C9FF", true);
            Line(data.Explanation, White);
            Line(data.Hint, "B0B6C0");
            return box;
        }));
    }

    static bool HasHelp(Control control) => ToolTip.GetTip(control) is ParameterTip { Explanation.Length: > 0 };
    static void Help(Control control, string title, string explanation, string unit = "")
    {
        var heading = string.IsNullOrWhiteSpace(unit) ? title : $"{title}   ·   {unit}";
        var hint = ToolTip.GetTip(control) switch { string s => s, ParameterTip p => p.Hint, _ => "" };
        int drag = hint.IndexOf("左右拖动", StringComparison.Ordinal);
        if (drag >= 0) hint = hint[drag..];
        if (hint == title || hint == heading || explanation.Contains(hint, StringComparison.Ordinal)) hint = "";
        if (control is TextBlock label) label.Background ??= Brushes.Transparent;
        ToolTip.SetShowDelay(control, 450);
        ToolTip.SetBetweenShowDelay(control, 100);
        ToolTip.SetShowOnDisabled(control, true);
        ToolTip.SetTip(control, new ParameterTip(heading, explanation, hint));
        AutomationProperties.SetHelpText(control, $"{heading}  {explanation}  {hint}".TrimEnd());
    }

    void ScriptRow(Controls body, string component, string key, TextBlock label, Control input, object initial)
    {
        var unit = Playback.Unit(project.Module, component, key);
        var tip = Playback.Tooltip(project.Module, component, key);
        if (string.IsNullOrWhiteSpace(tip)) tip = $"{component}.{key}   ·   默认值 {initial}";
        // Older drawers may already have appended a unit to the caption.
        if (unit.Length > 0 && label.Text is { } title && title.EndsWith(" " + unit, StringComparison.Ordinal))
            label.Text = title[..^unit.Length].TrimEnd();
        ParameterRow(body, label, input, tip, unit);
    }

    static void ModuleRow(Controls body, ObjectField field, TextBlock label, Control input)
    {
        ParameterRow(body, label, input,
            $"{field.Tooltip}  范围 {field.Min} – {field.Max}，默认值 {field.Default}。".TrimStart(), field.Unit);
    }

    static void ParameterRow(Controls body, TextBlock label, Control input, string tip, string unit)
    {
        string title = label.Text ?? "";
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        Help(label, title, tip, unit);
        if (input is Grid vector)
        {
            foreach (var axis in vector.Children.OfType<Grid>())
                foreach (var child in axis.Children)
                    Help(child, title + " " + ((TextBlock)axis.Children[0]).Text, tip, unit);
        }
        else Help(input, title, tip, unit);
        if (unit.Length == 0) body.Add(Columns("84,*", label, input));
        else
        {
            var suffix = Label("  " + unit, Gray, 11);
            suffix.TextTrimming = TextTrimming.CharacterEllipsis;
            Help(suffix, title, tip, unit);
            body.Add(Columns("84,*,40", label, input, suffix));
        }
    }
}
