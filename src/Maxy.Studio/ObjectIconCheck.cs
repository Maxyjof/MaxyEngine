using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifyHelpPopup(TextBlock label, string expected, Action<string> shot, string name)
    {
        if (ToolTip.GetTip(label) is not ParameterTip tip || !tip.Explanation.Contains(expected) ||
            !tip.Hint.Contains("左右拖动")) throw new Exception("Missing field help on " + label.Text);
        // Capture the actual tooltip in the same render target as the editor.
        ToolTip.SetShouldUseOverlayLayer(label, true);
        ToolTip.SetPlacement(label, PlacementMode.Bottom);
        try
        {
            ToolTip.SetIsOpen(label, true);
            await Task.Delay(180);
            if (!ToolTip.GetIsOpen(label) || !this.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Text == tip.Explanation && t.Bounds.Height > 0))
                throw new Exception("Tooltip did not render: " + name);
            shot(name);
        }
        finally
        {
            ToolTip.SetIsOpen(label, false);
            label.ClearValue(ToolTip.PlacementProperty);
            label.ClearValue(ToolTip.ShouldUseOverlayLayerProperty);
        }
    }

    async Task VerifyObjectIcons(Action<string> shot)
    {
        if (project.ModuleName != "Sandbox") return;
        var original = view.Scene;
        var selected = view.Selection.ToArray();
        int start = undo.Count;
        var index = Array.FindIndex(original.Items, n => n.Kind == "Torus" && n.Parent != null);
        if (index < 0) return;
        var ring = original.Items[index];
        int parent = Array.FindIndex(original.Items, n => n.Id == ring.Parent);
        foreach (var p in project.Module.Prefabs)
            if (ObjectStyle(p, null, false).Path != Cube) throw new Exception("Unexpected shape icon");
        if (ComponentPath("Pulse") == CodeIcon || ComponentPath(new ComponentIcon("Bad", "bad")) != CodeIcon)
            throw new Exception("Custom component glyph");
        void Replace(Node node)
        {
            var nodes = original.Items.ToArray();
            nodes[index] = node;
            Edit(new(nodes));
        }
        try
        {
            Select([index], false);
            await Task.Delay(160);
            shot("icons-default");
            var menu = IconMenu(ring, Replace);
            try
            {
                menu.Open(view);
                await Task.Delay(180);
                using var bmp = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(menu.Bounds.Width), (int)Math.Ceiling(menu.Bounds.Height)));
                bmp.Render(menu);
                bmp.Save(Path.Combine(Program.Root, "Verification", project.ModuleName, "icon-picker.png"), new PngBitmapEncoderOptions());
                menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "星标")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            finally { menu.Close(); }
            if (view.Scene.Items[index].EditorIcon != "Star") throw new Exception("Icon menu");
            await Task.Delay(160);
            shot("icons-star");
            Replace(ring with { EditorIcon = "component:Pulse", Components = new() { ["Pulse"] = new(), ["Spin"] = new() } });
            await Task.Delay(160);
            shot("icons-component");
            foreach (var (key, expected) in new[] { ("Pulse.Speed", "3.14"), ("Pulse.Amplitude", "85%"), ("Spin.Speed", "反向") })
            {
                var input = inspector.GetVisualDescendants().OfType<TextBox>().Single(c => Equals(c.Tag, key));
                var row = (Grid)input.Parent!;
                if (!row.Children.All(HasHelp)) throw new Exception("Incomplete field help: " + key);
                await VerifyHelpPopup((TextBlock)row.Children[0], expected, shot, "help-" + key);
            }
            var toggle = inspector.GetVisualDescendants().OfType<CheckBox>().First(c => c.Tag == null);
            toggle.IsChecked = false;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!view.Scene.Items[index].DisabledComponents.Contains("Pulse"))
                throw new Exception("Component checkbox did not disable Pulse");
            await Task.Delay(150);
            shot("component-disabled");
            Restore(undo, redo);
            Select([parent], false);
            var active = inspector.GetVisualDescendants().OfType<CheckBox>().Single(b => Equals(b.Tag, "Object.Active"));
            active.IsChecked = false;
            active.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!view.Scene.InactiveIds().Contains(ring.Id) || view.WorldVertices(index).Length != 0)
                throw new Exception("Subtree activation");
            await Task.Delay(180);
            shot("icons-off");
            search.Text = "is:inactive";
            await Task.Delay(150);
            if (!visibleNodes.Contains(index) || visibleNodes.Count == original.Items.Length) throw new Exception("Inactive filter");
            shot("icons-filter");
        }
        finally
        {
            search.Text = "";
            while (undo.Count > start)
            {
                int count = undo.Count;
                Restore(undo, redo);
                if (count == undo.Count) throw new Exception("Icon undo failed");
            }
            Select(selected, false);
        }
        if (view.Scene != original) throw new Exception("Icon undo did not restore original scene");
    }
}
