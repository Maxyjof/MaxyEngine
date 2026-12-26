using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace Maxy.Player;

sealed partial class GameWindow
{
    private DebugInspection? inspection;
    private Border? pairing;

    partial void StartInspection(PlayerOptions options)
    {
        if (options.Debug == null) return;
        inspection = new(project, () => play, () => paused, SetPaused, scene =>
        {
            surface.DebugScene = scene;
            drawnSize = default;
        });
        ScriptLogSink = inspection.ScriptMessage;
        inspection.Log("info", "已启动真机调试");
        Title += "    /    F8 调试码";
    }

    partial void AttachInspector(PlayerOptions options, Grid layout)
    {
        if (options.Debug == null || inspection == null) return;
        var host = new DebugWebHost(options.Debug, inspection);
        Closed += (_, _) => host.Dispose();
        var code = Label(16);
        code.Text = host.Instructions;
        pairing = Overlay(code, VerticalAlignment.Center);
        pairing.IsVisible = false;
        layout.Children.Add(pairing);
    }

    partial void InspectKey(Key key)
    {
        if (key == Key.F8 && pairing != null) pairing.IsVisible = !pairing.IsVisible;
    }

    partial void ReportPause(bool value) =>
        inspection?.Log("info", value ? "模拟已暂停" : "模拟继续");

    partial void ReportFrame(double interval) => inspection?.Present(interval);
    partial void ResetInspection() => inspection?.Reset();
}
