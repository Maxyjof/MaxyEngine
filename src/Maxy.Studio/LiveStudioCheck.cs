using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Maxy.Debugging;

namespace Maxy.Studio;

sealed partial class Studio
{
    async void OnVerifyLive(object? sender, EventArgs args)
    {
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(Program.Root, "Verification", "Live")).FullName;
            await Task.Delay(320);
            OpenLiveStudio();
            await remote!.Verify(folder);
            remote.Window.Close();
            File.WriteAllText(Path.Combine(folder, "verified.txt"), "PASS live connection, pause, field update, resume, logs and disconnect");
            closing = true;
            Close();
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(Program.Root, "verify-live-error.log"), ex.ToString());
            Environment.Exit(2);
        }
    }

    sealed partial class LivePanel
    {
        public async Task Verify(string output)
        {
            var url = Environment.GetEnvironmentVariable("MAXY_DEBUG_ENDPOINT") ?? "";
            if (!url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal))
                throw new ArgumentException("Verification requires a local test Player.");
            address.Text = url;
            secret.Text = Environment.GetEnvironmentVariable("MAXY_DEBUG_TOKEN");
            Environment.SetEnvironmentVariable("MAXY_DEBUG_TOKEN", null);
            await Connect();
            timer.Stop();
            if (current is not { CanPause: true } || current.Objects.Length == 0 || !string.IsNullOrEmpty(secret.Text))
                throw new InvalidOperationException("Cannot attach to Player. " + status.Text);
            var obj = current.Objects.First(o => o.Id == selected);
            float X() => current!.Objects.First(o => o.Id == obj.Id).Components.SelectMany(c => c.Fields)
                .Single(f => f.Key == "x").Value.GetSingle();
            float original = X();
            await Change((c,t) => c.PauseAsync(true,t));
            if (current?.Paused != true) throw new Exception("Pause failed");
            var input = (TextBox)controls.Single(c => c.Field.Key == "x").Control;
            input.Focus();
            await Task.Delay(120);
            input.Text = "x + 1/4";
            await Poll();
            if (input.Text != "x + 1/4") throw new Exception("Poll replaced a focused edit");
            search.Focus();
            for (int i = 0; i < 100 && (writing || polling); i++) await Task.Delay(50);
            if (Math.Abs(X() - original - .25f) > .0001f) throw new Exception("Live expression failed");
            await Change((c,t) => c.EditAsync(obj.Id, "x", original, t));
            await Change((c,t) => c.PauseAsync(false,t));
            if (current?.Paused != false || current.Logs.Length < 3 || Math.Abs(X() - original) > .0001f)
                throw new Exception("Resume or field restore failed");
            for (int i = 0; i < 16; i++) { await Task.Delay(160); await Poll(); }
            CheckAlignment(Window, "live-studio");
            using var image = new RenderTargetBitmap(new PixelSize((int)Window.Bounds.Width, (int)Window.Bounds.Height));
            image.Render(Window);
            image.Save(Path.Combine(output, "live-studio.png"), new PngBitmapEncoderOptions());
            Disconnect();
            if (items.Children.Count != 0 || logs.Children.Count != 0 || timer.IsEnabled)
                throw new Exception("Disconnect did not clear state");
        }
    }
}
