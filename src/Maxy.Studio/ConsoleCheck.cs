using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Called only for an isolated project created by --verify-iteration.
    async Task VerifyConsolePanel(string file, string source, string dir)
    {
        static void Check(bool ok, string step)
        {
            if (!ok) throw new Exception("Console failed: " + step);
        }
        static void Capture(Window window, string path)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
            CheckAlignment(window, Path.GetFileNameWithoutExtension(path));
            image.Render(window);
            image.Save(path, new PngBitmapEncoderOptions());
        }
        T Find<T>(string tag) where T : Control => this.GetVisualDescendants().OfType<T>()
            .Single(c => c.IsEffectivelyVisible && Equals(c.Tag, "Log." + tag));
        void Click(string tag) => Find<Button>(tag).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        showConsoleTab!();
        await Task.Delay(150);
        Click("Clear");
        Check(entries.Count == 0, "clear");
        Click("Play"); Click("Pause"); Click("Collapse");
        var injected = source.Replace("time += deltaSeconds;", """
            if (time == 0)
                    {
                        for (int i = 0; i < 3; i++) LogWarning("移动速度超过建议范围");
                        LogError("缺少目标对象，已停止移动");
                    }
                    time += deltaSeconds;
            """);
        File.WriteAllText(file, injected);
        Toggle();
        for (int i = 0; i < 200 && !paused; i++) await Task.Delay(50);
        Check(view.Game != null && paused && view.Time <= 1d / 60 + .00001, "pause after first error");
        Check(entries.Count(e => e.Message == "摆动组件已启动") == 1, "clear on play");
        var error = entries.Single(x => x.Level == LogLevel.Error);
        Check(error.File == file && error.Line > 0 && error.Detail!.Contains("Sway"), "script location");
        consoleSelected = error.Id;
        RefreshConsole();
        await Task.Delay(200);
        var list = Find<ListBox>("List");
        Check(list.ItemCount == 4 && FilterConsole().Rows.Any(row => row.Count == 3), "collapse");
        Check(Find<TextBox>("Detail").Text!.Contains("Sway.cs"), "selection");
        Capture(this, Path.Combine(dir, "console-play.png"));
        Select([], false);
        Check(LocateConsoleEntity(error) && view.Selected == 0 && !view.GameTab, "focus script owner");
        view.Reset();
        Click("Info"); Click("Warning");
        Check(list.ItemCount == 1 && FilterConsole().Counts.SequenceEqual(new[] { 2, 3, 1 }), "independent filters");
        Click("Error");
        Check(list.ItemCount == 0, "hide all");
        Click("Warning"); Click("Info"); Click("Error");
        var search = Find<TextBox>("Search");
        search.Text = "建议范围";
        await Task.Delay(160);
        Check(list.ItemCount == 1 && FilterConsole().Rows[0].Count == 3, "query");
        Click("Collapse");
        Check(list.ItemCount == 3, "expand");
        search.Text = "";
        await Task.Delay(140);
        Click("Play"); Click("Pause");
        Toggle();
        await Task.Delay(120);
        RefreshConsole();
        OpenConsole();
        await Task.Delay(280);
        var window = consoleWindow ?? throw new Exception("Console window missing");
        Check(window.GetVisualDescendants().OfType<ListBox>().Single().ItemCount == list.ItemCount, "shared history");
        Capture(window, Path.Combine(dir, "console-window.png"));
        window.Close();
        collapseLogs = true;
        dock.SetDual(true);
        await Task.Delay(270);
        Capture(this, Path.Combine(dir, "console-dual.png"));
        collapseLogs = false;
        dock.SetDual(false);
        showConsoleTab();
        ClearConsole();
    }
}
