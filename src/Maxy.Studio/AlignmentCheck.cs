using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Glyph = Avalonia.Controls.Shapes.Path;

namespace Maxy.Studio;

sealed partial class Studio
{
    static void CheckAlignment(Window window, string name)
    {
        int count = 0, headers = 0;
        var report = Directory.CreateDirectory(Path.Combine(Program.Root, "Verification")).FullName;
        var failures = new List<string>();
        foreach (var panel in window.GetVisualDescendants().OfType<Panel>())
        {
            if (!panel.IsEffectivelyVisible || panel.Bounds.Width <= 0 ||
                panel is not (StackPanel { Orientation: Orientation.Horizontal } or Grid)) continue;
            bool header = Equals(panel.Tag, "Component.Header");
            var children = panel.Children.Where(c => c.IsEffectivelyVisible && c.Bounds.Height > 0 && c.Bounds.Width > 0).ToArray();
            if (!children.Any(c => c is TextBlock) || panel.Bounds.Height > 36 ||
                panel is Grid && children.Any(c => Grid.GetRow(c) != 0)) continue;
            var label = children.OfType<TextBlock>().First();
            if (header) headers++;
            foreach (var child in children)
            {
                if (child is not (Glyph or TextBox or ComboBox or CheckBox) && !Equals(child.Tag, "Scale.Lock")) continue;
                count++;
                double y = child.Bounds.Center.Y;
                if (child is Glyph { Data: { } path, Stretch: Avalonia.Media.Stretch.None } glyph)
                    y = glyph.Bounds.Top + path.Bounds.Center.Y;
                if (Math.Abs(y - label.Bounds.Center.Y) > 1.1 ||
                    child.Bounds.Top < -1 || child.Bounds.Bottom > panel.Bounds.Height + 1)
                    failures.Add($"{name} {label.Text} {child.GetType().Name} y={y:F1} text={label.Bounds.Center.Y:F1} h={panel.Bounds.Height}");
                if (header && child is CheckBox && child.Bounds.Height < 20)
                    throw new Exception("Clipped component toggle");
            }
        }
        if (failures.Count > 0) throw new Exception("Alignment: " + string.Join(" / ", failures.Take(6)));
        if (name == "icons-component" && (count < 10 || headers < 3))
            throw new Exception("Missing transform or component alignment coverage");
        File.AppendAllText(Path.Combine(report, "alignment.tsv"), $"{name}\t{count}\t{headers}\n");
    }
}
