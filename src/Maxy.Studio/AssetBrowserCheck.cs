using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class AssetBrowser
    {
        internal void VerifyFolderCreation()
        {
            const string name = "资源验证 01";
            var path = CreateFolder(Root, name);
            if (!Directory.Exists(path)) throw new Exception("Missing folder");
            try { CreateFolder(Root, name); }
            catch (IOException) { return; }
            throw new Exception("Duplicate folder accepted");
        }

        internal async Task Verify(Action<string> screenshot)
        {
            static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            static void Check(bool value, string reason)
            {
                if (!value) throw new Exception("Asset browser: " + reason);
            }
            async Task Idle()
            {
                await Task.Delay(180);
                for (int i = 0; i < 150 && active != null; i++) await Task.Delay(20);
                Check(active == null, "resource search timed out");
                await Task.Delay(100);
            }
            var original = studio.view.Scene;
            try
            {
                Check(FolderName("模型 01") == "模型 01", "folder name");
                foreach (var name in new[] { "..", "aux.txt", "a/b", ".maxy", "Bin", "Code\\SDK" })
                {
                    try { FolderName(name); throw new Exception("Unsafe name accepted: " + name); }
                    catch (ArgumentException) { }
                }
                Click(buttons[0].Button);
                Check(selected == visible[0].Key && studio.view.Scene == original, "select should not instantiate");
                await Task.Delay(120);
                screenshot("asset-tiles");
                Click(source);
                await Idle();
                Check(Folder == Root && previous.IsEnabled && visible.Any(i => i.Path == studio.project.Manifest), "manifest");
                Click(mode);
                var file = visible.First(i => i.Path == studio.project.Manifest);
                SelectItem(file);
                await Task.Delay(120);
                screenshot("asset-files");
                studio.MaximizePanel(new(2));
                try
                {
                    await Task.Delay(180);
                    screenshot("asset-wide");
                }
                finally { studio.dock.RestoreMaximized(); }
                Open(file);
                Check(preview.IsVisible, "read-only preview");
                ClosePreview();
                category = 6;
                filter.Text = "not-a-match";
                filter.Text = "game";
                Search();
                await Idle();
                Check(visible.Count > 0 && visible.All(i => i.Type == "配置" && i.Title.Contains("game", StringComparison.OrdinalIgnoreCase)), "search/type");
                Click(previous);
                Check(Folder == null && next.IsEnabled, "back");
                Click(next);
                await Idle();
                Check(Folder == Root && category == 0 && filter.Text == "", "forward");
            }
            finally
            {
                list = false;
                history.Clear();
                history.Add(null);
                current = 0;
                EnterFolder();
                studio.view.Focus();
            }
        }
    }
}
