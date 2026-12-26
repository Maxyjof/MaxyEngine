using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class Studio
{
    // The lower half of a split shares the same dock group as its upper half.
    readonly record struct PanelTarget(int Group, bool Lower = false);
    PanelTarget activePanel = new(3);
    bool focusLower, maximizeOnPlay, automaticMaximize;
    readonly Button restorePanel = Btn("还原视图", () => { });

    void InstallPanelFocus(Grid left, Grid middle)
    {
        Grid? focusedGrid = null;
        Action? restore = null;
        void Isolate(Grid grid, bool lower)
        {
            var rows = grid.RowDefinitions.Select(r => (r.Height, r.MinHeight)).ToArray();
            var children = grid.Children.Select(c => (Control: c, c.IsVisible)).ToArray();
            focusedGrid = grid;
            int keep = lower ? 2 : 0;
            foreach (var c in grid.Children) c.IsVisible = Grid.GetRow(c) == keep;
            for (int i = 0; i < 3; i++)
            {
                grid.RowDefinitions[i].MinHeight = 0;
                grid.RowDefinitions[i].Height = i == keep ? GridLength.Star : new GridLength(0);
            }
            restore = () =>
            {
                for (int i = 0; i < rows.Length; i++)
                    (grid.RowDefinitions[i].Height, grid.RowDefinitions[i].MinHeight) = rows[i];
                foreach (var (c, visible) in children) c.IsVisible = visible;
                focusedGrid = null;
            };
        }

        restorePanel.Content = Caption("M6 2H18V14H14 M2 6H14V18H2Z", "还原", White, 13);
        restorePanel.Height = 22;
        restorePanel.Background = Ink(Blue);
        restorePanel.Padding = new(7, 0);
        restorePanel.IsVisible = false;
        Describe(restorePanel, "还原之前的布局   Shift+Space / Esc");
        restorePanel.Click += (_, _) => dock.RestoreMaximized();
        dock.MaximizedChanged = id =>
        {
            keys.Clear();
            CloseScenePopup();
            restore?.Invoke();
            restore = null;
            restorePanel.IsVisible = id >= 0;
            if (id < 0) automaticMaximize = false;
            if (dock.Dual && id is 0 or 3) Isolate(id == 3 ? middle : left, focusLower);
            if (id == 3 && focusLower) second?.Focus();
            else if (id == 3 || id < 0 && activePanel.Group == 3) view.Focus();
            if (id == 0 && focusLower || id < 0) RefreshConsole();
            focusLower = false;
        };
        dock.StoreRatios = () =>
        {
            static double Ratio(Grid g) => g.RowDefinitions[2].Height.Value / Math.Max(.0001, g.RowDefinitions[0].Height.Value);
            if (!dock.Dual) return;
            if (left != focusedGrid) dock.LogRatio = Ratio(left);
            if (middle != focusedGrid) dock.SceneRatio = Ratio(middle);
        };

        void Track(object? source)
        {
            if (dock.Maximized >= 0 || source is not Control c || !dock.IsVisualAncestorOf(c)) return;
            if (liveGame == c || liveGame.IsVisualAncestorOf(c)) activePanel = new(3, true);
            else if (consoleRows == c || consoleRows.IsVisualAncestorOf(c)) activePanel = new(0, true);
            else activePanel = new(dock.PaneAt(c));
        }
        AddHandler(PointerMovedEvent, (_, e) => Track(e.Source), RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, (_, e) => Track(e.Source), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (Designing || e.Handled || view.IsFlying || drag != null || numericStart != null || tutorial.IsVisible ||
                openSheet != null || e.Source is TextBox) return;
            if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Shift)
                MaximizePanel(activePanel);
            else if (e.Key == Key.Escape && dock.Maximized >= 0) dock.RestoreMaximized();
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    void MaximizePanel(PanelTarget target)
    {
        if (dock.Maximized >= 0) { dock.RestoreMaximized(); return; }
        CommitInspectorEdit();
        activePanel = target;
        focusLower = target.Lower && dock.Dual;
        dock.ToggleMaximize(target.Group);
        focusLower = false;
    }

    void FocusHeader(Control header, PanelTarget target)
    {
        header.AddHandler(DoubleTappedEvent, (_, e) =>
        {
            MaximizePanel(target);
            e.Handled = true;
        }, RoutingStrategies.Bubble, true);
        var command = new MenuItem();
        command.Click += (_, _) => MaximizePanel(target);
        var menu = new ContextMenu { Items = { command } };
        menu.Opening += (_, _) => command.Header = (dock.Maximized >= 0 ? "还原视图" : "最大化视图") + "    Shift+Space";
        if (target.Group == 3)
        {
            var play = new MenuItem();
            play.Click += (_, _) => maximizeOnPlay = !maximizeOnPlay;
            menu.Opening += (_, _) => play.Header = (maximizeOnPlay ? "✓  " : "") + "运行时最大化游戏";
            menu.Items.Add(play);
        }
        header.ContextMenu = menu;
    }

    void ShowView(bool game)
    {
        if (Designing) SetDesigning(false);
        dock.ShowPane(3);
        activePanel = new(3, dock.Dual && game);
        if (!dock.Dual) Tab(game);
        else if (game) second?.Focus();
        else view.Focus();
    }

    void FocusGameOnPlay()
    {
        if (!maximizeOnPlay) return;
        dock.RestoreMaximized();
        MaximizePanel(new(3, dock.Dual));
        automaticMaximize = true;
    }

    async Task VerifyPanelFocus(Action<string> screenshot)
    {
        if (!dock.Dual || second == null) throw new Exception("Dual layout required");
        var before = (view.Bounds.Size, second.Bounds.Size, consoleRows.Bounds.Size);
        foreach (var t in new[] { new PanelTarget(3), new PanelTarget(3,true), new PanelTarget(0,true), new PanelTarget(0), new PanelTarget(1) })
        {
            MaximizePanel(t);
            await Task.Delay(170);
            if (dock.Maximized != t.Group ||
                t.Group == 3 && (view.IsEffectivelyVisible == t.Lower || second.IsEffectivelyVisible != t.Lower) ||
                t.Group == 0 && consoleRows.IsEffectivelyVisible != t.Lower)
                throw new Exception($"Maximize mismatch {t}");
            if (t.Group == 3) screenshot(t.Lower ? "max-game" : "max-scene");
            dock.RestoreMaximized();
            await Task.Delay(110);
            if (before != (view.Bounds.Size, second.Bounds.Size, consoleRows.Bounds.Size))
                throw new Exception($"Split proportions changed after {t}");
        }
        maximizeOnPlay = true;
        Toggle();
        await Task.Delay(160);
        if (view.Game == null || !automaticMaximize || dock.Maximized != 3 || !second.IsEffectivelyVisible)
            throw new Exception("Maximize on play failed");
        Toggle();
        maximizeOnPlay = false;
        await Task.Delay(120);
        if (dock.Maximized >= 0 || !view.IsEffectivelyVisible || !second.IsEffectivelyVisible)
            throw new Exception("Restore after play failed");
    }
}
