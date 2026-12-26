namespace Maxy.Runtime;

/// <summary>Interpolation from this key to the following one.</summary>
public enum UiEase { Smooth, Linear, Hold }

/// <summary>Absolute panel offsets in logical pixels. Time is measured in seconds.</summary>
public readonly record struct UiKey(double Time, double X, double Y, UiEase Ease = UiEase.Smooth);

/// <summary>Immutable sequence shared by any number of panel animators.</summary>
public sealed class UiClip
{
    readonly UiKey[] keys;
    public string Name { get; }
    public bool Loop { get; }
    public string? Next { get; }
    public double Duration => keys[^1].Time;

    public UiClip(string name, UiKey[] keys, bool loop = false, string? next = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(keys);
        if (next != null) ArgumentException.ThrowIfNullOrWhiteSpace(next);
        if (loop && next != null) throw new ArgumentException("循环动画不能自动跳转到另一状态。", nameof(next));
        if (keys.Length < 2 || keys[0].Time != 0)
            throw new ArgumentException("动画至少需要两个关键帧，首帧时间应为 0。", nameof(keys));
        double previous = -1;
        foreach (var key in keys)
        {
            if (!double.IsFinite(key.Time) || key.Time <= previous || !Enum.IsDefined(key.Ease) ||
                !double.IsFinite(key.X) || !double.IsFinite(key.Y))
                throw new ArgumentException("时间必须严格递增，坐标和时间需为有限值，插值模式必须有效。", nameof(keys));
            previous = key.Time;
        }
        this.keys = (UiKey[])keys.Clone();
        Name = name;
        Loop = loop;
        Next = next;
    }

    /// <summary>Evaluate one pass without modifying a panel. Out-of-range times clamp to the nearest endpoint.</summary>
    public (double X, double Y) Sample(double time)
    {
        if (!double.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
        if (time <= 0) return (keys[0].X, keys[0].Y);
        if (time >= Duration) return (keys[^1].X, keys[^1].Y);
        int left = 0, right = keys.Length - 1;
        while (right - left > 1)
        {
            var mid = left + (right - left) / 2;
            if (keys[mid].Time <= time) left = mid;
            else right = mid;
        }
        var a = keys[left];
        var b = keys[right];
        return Mix((a.X, a.Y), (b.X, b.Y), (time - a.Time) / (b.Time - a.Time), a.Ease);
    }

    internal static (double X, double Y) Mix((double X, double Y) a, (double X, double Y) b, double t, UiEase ease)
    {
        t = ease switch { UiEase.Hold => 0, UiEase.Smooth => t * t * (3 - 2 * t), _ => t };
        return (double.Lerp(a.X, b.X, t), double.Lerp(a.Y, b.Y, t));
    }
}

/// <summary>Game-thread animation state machine. Advance from the owning session's simulation step.</summary>
public sealed class UiAnimator
{
    readonly GameUI.Panel panel;
    readonly Dictionary<string, UiClip> clips = new(StringComparer.Ordinal);
    UiClip? active;
    (double X, double Y) origin;
    double transition, elapsed;
    public string? State => active?.Name;
    public bool IsPlaying => active != null;

    public UiAnimator(GameUI.Panel panel, params UiClip[] clips)
    {
        this.panel = panel ?? throw new ArgumentNullException(nameof(panel));
        ArgumentNullException.ThrowIfNull(clips);
        foreach (var clip in clips)
        {
            ArgumentNullException.ThrowIfNull(clip);
            this.clips.Add(clip.Name, clip);
        }

        // An automatic path must end at a terminal state or an explicit looping clip.
        // This bounds Tick even when one update spans an arbitrarily long period.
        var verified = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clip in clips)
        {
            if (verified.Contains(clip.Name)) continue;
            var path = new HashSet<string>(StringComparer.Ordinal);
            var current = clip;
            while (current.Next is { } next && !verified.Contains(current.Name))
            {
                if (!path.Add(current.Name))
                    throw new ArgumentException($"动画状态形成环路「{current.Name}」，请使用 loop 循环。", nameof(clips));
                if (!this.clips.TryGetValue(next, out current))
                    throw new ArgumentException($"找不到后续动画「{next}」。", nameof(clips));
            }
            verified.UnionWith(path);
        }
    }

    /// <summary>Interrupt immediately, optionally easing from the current pose to the first key before playback.</summary>
    public void Play(string state, double blendSeconds = 0)
    {
        if (!(blendSeconds >= 0 && double.IsFinite(blendSeconds))) throw new ArgumentOutOfRangeException(nameof(blendSeconds));
        if (!clips.TryGetValue(state, out var clip)) throw new ArgumentException($"找不到动画「{state}」。", nameof(state));
        origin = (panel.X, panel.Y);
        active = clip;
        elapsed = 0;
        transition = blendSeconds;
        if (transition == 0) (panel.X, panel.Y) = clip.Sample(0);
    }

    /// <summary>Keep the current pose and cancel any automatic transition.</summary>
    public void Stop() => active = null;

    public void Tick(double seconds)
    {
        if (!(seconds >= 0 && double.IsFinite(seconds))) throw new ArgumentOutOfRangeException(nameof(seconds));
        while (active is { } clip)
        {
            if (transition > 0)
            {
                if (seconds < transition - elapsed)
                {
                    elapsed += seconds;
                    (panel.X, panel.Y) = UiClip.Mix(origin, clip.Sample(0), elapsed / transition, UiEase.Smooth);
                    return;
                }
                seconds -= transition - elapsed;
                elapsed = transition = 0;
            }

            if (seconds < clip.Duration - elapsed)
            {
                elapsed += seconds;
                (panel.X, panel.Y) = clip.Sample(elapsed);
                return;
            }

            seconds -= clip.Duration - elapsed;
            if (clip.Loop)
            {
                elapsed = seconds % clip.Duration;
                (panel.X, panel.Y) = clip.Sample(elapsed);
                return;
            }
            if (clip.Next == null)
            {
                (panel.X, panel.Y) = clip.Sample(clip.Duration);
                Stop();
                return;
            }
            elapsed = 0;
            active = clips[clip.Next];
        }
    }
}
