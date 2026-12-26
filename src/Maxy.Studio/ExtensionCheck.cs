using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifyExtensions(Action<string> shot)
    {
        static void Check(bool valid, string step)
        {
            if (!valid) throw new Exception("Extension test: " + step);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!extensionError, "load " + status.Text);
        Check(extensions.Compiler?.Assembly?.IsCollectible == true &&
            !project.Module.GetType().Assembly.GetReferencedAssemblies().Any(a => a.Name == "Maxy.Editor"),
            "editor isolation");
        Check(extensions.Commands.ContainsKey("工具/轨道实验室") && extensions.Drawers.ContainsKey(("Orbit", "Speed")), "discovery");
        var ctx = new ExtensionContext(this);
        var id = ctx.Selection!.Id;
        string Read(string name) => ctx.Read(id, "Orbit", name);
        string prior = Read("Direction");
        var button = inspector.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, "Extension.反转轨道方向"));
        Click(button);
        Check(Read("Direction") != prior, "inspector edit");
        Restore(undo, redo);
        Check(Read("Direction") == prior, "undo");
        await Task.Delay(160);
        Check(inspector.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "角速度" && HasHelp(t)), "property drawer");
        shot("extension-inspector");
        var fields = inspector.GetVisualDescendants().OfType<TextBlock>().ToArray();
        await VerifyHelpPopup(fields.Single(t => t.Text == "角速度"), "6 秒", shot, "help-orbit");
        await VerifyHelpPopup(fields.Single(t => t.Text == "轨迹分段"), "256", shot, "help-segments");
        var tools = ((Menu)menuHost.Child!).Items.OfType<MenuItem>().Single(item => Equals(item.Header, "工具"));
        var menu = tools.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "轨道实验室"));
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(extensions.Windows.Count == 1, "menu command");
        Click(extensionBar.Children.OfType<Button>().First());
        await Task.Delay(220);
        var window = extensions.Windows.Values.Single().Window;
        void Capture(string name)
        {
            CheckAlignment(window, name);
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
            image.Render(window);
            image.Save(Path.Combine(Program.Root, "Verification", name + ".png"), new PngBitmapEncoderOptions());
        }
        Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith("轨道对象") == true && HasHelp(t)), "custom control tooltip");
        Capture("extension-window");
        var speed = float.Parse(Read("Speed"), System.Globalization.CultureInfo.InvariantCulture);
        Click(window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, "Extension.角速度加倍")));
        Check(float.Parse(Read("Speed"), System.Globalization.CultureInfo.InvariantCulture) == speed * 2, "window operation");
        await Task.Delay(140);
        Capture("extension-double");
        Restore(undo, redo);
        window.Close();
        Check(view.Scene == saved && extensions.Windows.Count == 0, "restored");
    }

    async Task VerifyExtensionReload(string dir, Func<Func<bool>, Task> until)
    {
        await extensionTask;
        var prior = extensions;
        if (prior.Compiler?.Assembly == null) throw new Exception("Extension not loaded");
        var source = Path.Combine(project.Root, "Editor", "OrbitTools.cs");
        string original = File.ReadAllText(source);
        File.WriteAllText(source, original + "\ninvalid C#");
        await until(() => extensionError);
        if (extensions != prior) throw new Exception("Lost previous plugin on compile error");
        File.WriteAllText(source, original.Replace("工具/轨道实验室", "工具/重新加载验证"));
        await until(() => !extensionError && extensions.Commands.ContainsKey("工具/重新加载验证"));
        File.AppendAllText(Path.Combine(dir, "iteration.txt"), "PASS editor compilation error recovery and reload\n");
    }
}
