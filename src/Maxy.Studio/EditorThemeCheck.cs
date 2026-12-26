using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Use real controls and a throwaway settings draft. The dialog is never saved.
    async Task VerifyControlTheme(Action<string> screenshot)
    {
        if (project.ModuleName != "Sandbox") return;
        if (search.IsEffectivelyVisible)
        {
            search.Focus();
            await Task.Delay(100);
            screenshot("theme-search");
        }

        var dialog = SettingsWindow(false);
        var closed = dialog.ShowDialog(this);
        try
        {
            await Task.Delay(160);
            var controls = dialog.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToArray();
            var width = (TextBox)controls.OfType<TextBlock>().First(t => t.Tag is TextBox).Tag!;
            var save = controls.OfType<Button>().Single(b => Equals(b.Content, "保存"));
            var dropdown = controls.OfType<ComboBox>().First();
            if (dropdown.Bounds.Height < 20 || dropdown.Bounds.Height > 30 || dropdown.FontSize != EditorTheme.ControlFont)
                throw new InvalidOperationException("Unexpected combo box density");
            var idleSize = width.Bounds.Size;
            width.Focus();
            width.SelectAll();
            await Task.Delay(100);
            var border = width.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_BorderElement");
            if (width.Bounds.Size != idleSize || border == null ||
                (width.IsFocused && (border.BorderBrush as ISolidColorBrush)?.Color != Color.Parse("#" + EditorTheme.Accent)))
                throw new InvalidOperationException("Input focus state or field sizing failed");
            using var frame = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height));
            frame.Render(dialog);
            frame.Save(Path.Combine(Program.Root, "Verification", project.ModuleName, "theme-fields.png"), new PngBitmapEncoderOptions());

            width.Text = "320";
            await Task.Delay(100);
            if (save.IsEnabled) throw new InvalidOperationException("Invalid draft did not disable Save");
            frame.Render(dialog);
            frame.Save(Path.Combine(Program.Root, "Verification", project.ModuleName, "theme-disabled.png"), new PngBitmapEncoderOptions());
        }
        finally
        {
            dialog.Close();
            await closed;
            view.Focus();
        }
    }
}
