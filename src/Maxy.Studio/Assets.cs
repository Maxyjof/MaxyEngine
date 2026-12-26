using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly Dictionary<string, WriteableBitmap> assetPreviews = [];
    Action<bool>? arrangeAssetTabs;
    Action? showProjectTab;
    AssetBrowser assets = null!;
    bool AssetBrowserFocused => assets.IsKeyboardFocusWithin;

    WriteableBitmap AssetPreview(string kind)
    {
        if (!assetPreviews.TryGetValue(kind, out var bitmap))
            assetPreviews.Add(kind, bitmap = view.Preview(kind));
        return bitmap;
    }

    void DisposeAssets()
    {
        consoleWindow?.Close();
        renderConsole = null;
        assets.Dispose();
        foreach (var bitmap in assetPreviews.Values) bitmap.Dispose();
        assetPreviews.Clear();
    }

    Control Assets()
    {
        var panel = new Grid { RowDefinitions = new("25,*"), Background = Ink(PanelColor), ClipToBounds = true };
        var tabs = Row(1);
        Put(panel, Box(tabs, Inset, 0), 0);
        assets = new AssetBrowser(this);
        Put(panel, assets, 0, 1);
        var consoleView = BuildConsole();
        Put(panel, consoleView, 0, 1);
        Button TabHeader(string title, string glyph, string color)
        {
            var b = Btn("", () => { });
            b.Content = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 5,
                Children = { VectorIcon(glyph, color, 13), Label(title, White, 12) }
            };
            b.Height = 25;
            b.CornerRadius = default;
            b.Padding = new(8, 0);
            b.BorderThickness = new(0, 2, 0, 0);
            tabs.Children.Add(b);
            return b;
        }
        var projectTab = TabHeader("项目", AssetBrowser.FolderIcon, "DFBE82");
        var consoleTab = TabHeader("控制台", ConsoleIcon, Gray);
        projectTab.Click += (_, _) => Switch(false);
        consoleTab.Click += (_, _) => Switch(true);
        void Switch(bool console)
        {
            consoleView.IsVisible = console;
            assets.IsVisible = !console;
            projectTab.Background = Ink(console ? Inset : PanelColor);
            consoleTab.Background = Ink(console ? PanelColor : Inset);
            projectTab.BorderBrush = console ? Brushes.Transparent : Ink(Mint);
            consoleTab.BorderBrush = console ? Ink(Mint) : Brushes.Transparent;
            if (console) RefreshConsole();
            else assets.Reload();
        }
        refreshFiles = () => assets.Reload();
        bool bound = false;
        arrangeAssetTabs = dual =>
        {
            if (!bound)
            {
                dock.BindAssetTab(projectTab);
                dock.BindAssetTab(consoleTab);
                bound = true;
            }
            consoleTab.IsVisible = !dual;
            if (dual && consoleView.IsVisible) Switch(false);
        };
        showErrors = () =>
        {
            consoleQuery = "";
            levelEnabled[(int)LogLevel.Error] = true;
            dock.ShowPane(dock.Dual ? 0 : 2);
            if (!dock.Dual) Switch(true);
            consoleSelected = entries.LastOrDefault(x => x.Level == LogLevel.Error)?.Id ?? 0;
            RefreshConsole();
        };
        showConsoleTab = () => Switch(true);
        showProjectTab = () => Switch(false);
        Switch(false);
        return panel;
    }

    async Task VerifyAssetBrowser(Action<string> screenshot)
    {
        if (project.ModuleName != "Sandbox") return;
        dock.ShowPane(2);
        showProjectTab!();
        await assets.Verify(screenshot);
    }
}
