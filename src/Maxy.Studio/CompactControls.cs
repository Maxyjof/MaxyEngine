using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Fluent's full-size template has extra space for text. Use an icon-only
    // visual tree here, keeping the native keyboard, click and accessibility logic.
    static void CompactCheck(CheckBox box, double size)
    {
        box.Width = box.Height = 20;
        box.HorizontalAlignment = HorizontalAlignment.Center;
        box.VerticalAlignment = VerticalAlignment.Center;
        var check = VectorIcon("M1 6L5 10L13 2", "FFFFFF", size - 4);
        var mixed = new Border
        {
            Width = size - 6, Height = 2, Background = Ink("FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        var face = new Border
        {
            Width = size, Height = size, CornerRadius = new(2), BorderThickness = new(1),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Grid { Children = { check, mixed } }
        };
        box.Template = new FuncControlTemplate<CheckBox>((_, _) =>
            new Border { Background = Brushes.Transparent, Child = face });
        void Paint()
        {
            bool on = box.IsChecked != false;
            check.IsVisible = box.IsChecked == true;
            mixed.IsVisible = box.IsChecked == null;
            face.Background = Ink(on ? "447EBC" : "292A2D");
            face.BorderBrush = Ink(box.IsKeyboardFocusWithin || box.IsPointerOver ? Mint : on ? "447EBC" : "787C82");
        }
        box.IsCheckedChanged += (_, _) => Paint();
        box.PointerEntered += (_, _) => Paint();
        box.PointerExited += (_, _) => Paint();
        box.GotFocus += (_, _) => Paint();
        box.LostFocus += (_, _) => Paint();
        Paint();
    }
}
