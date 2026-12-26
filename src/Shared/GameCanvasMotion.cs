using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using System.Diagnostics;
using UI = Maxy.Runtime.GameUI;

namespace Maxy.Presentation;

public sealed partial class GameCanvas
{
    // World markers retain the camera's visibility decision. The design canvas
    // stays static so a newly edited item can always be selected immediately.
    private Action? Motion(Control view, UI.Element element)
    {
        if (EditMode || element.FadeMs <= 0) return null;
        var duration = TimeSpan.FromMilliseconds(Math.Min(element.FadeMs, 5000));
        if (view is Button button)
        {
            button.Transitions = new Transitions
            {
                new DoubleTransition { Property = Visual.OpacityProperty, Duration = duration }
            };
            button.PropertyChanged += (_, e) =>
            {
                if (e.Property == Button.IsPressedProperty || e.Property == InputElement.IsPointerOverProperty)
                    button.Opacity = button.IsPressed ? .65 : button.IsPointerOver ? .87 : 1;
            };
            return null;
        }
        if (element is not UI.Panel { WorldTarget: null }) return null;

        // Only run the clock during a fade. Keep the layout in place until
        // fade-out finishes, and reverse from the current opacity on retoggle.
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        bool? requested = null;
        long started = 0;
        double from = 0, to = 0;
        view.Opacity = 0;
        clock.Tick += (_, _) =>
        {
            var t = Math.Min(1, Stopwatch.GetElapsedTime(started).TotalMilliseconds / duration.TotalMilliseconds);
            view.Opacity = from + (to - from) * (t * t * (3 - 2 * t));
            if (t < 1) return;
            clock.Stop();
            view.IsVisible = to > 0;
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            clock.Stop();
            view.Opacity = to;
            view.IsVisible = to > 0;
        };
        return () =>
        {
            if (requested == element.Visible) return;
            requested = element.Visible;
            view.IsHitTestVisible = element.Visible;
            from = view.Opacity;
            to = element.Visible ? 1 : 0;
            clock.Stop();
            view.IsVisible = from > 0 || to > 0;
            if (from == to) return;
            started = Stopwatch.GetTimestamp();
            clock.Start();
        };
    }
}
