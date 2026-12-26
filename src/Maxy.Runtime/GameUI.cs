namespace Maxy.Runtime;

/// <summary>Optional game-owned UI. Keep the root while playing, or replace it to change layout.</summary>
public interface IGameUI
{
    GameUI.Root Interface { get; }
}

/// <summary>Retained controls. Update values on the game thread. Widths, heights and margins are logical pixels.</summary>
public static class GameUI
{
    public enum Anchor { TopLeft, TopCenter, TopRight, CenterLeft, Center, CenterRight, BottomLeft, BottomCenter, BottomRight }

    public sealed class Root(params Panel[] panels)
    {
        public IReadOnlyList<Panel> Panels { get; } = Array.AsReadOnly(panels.ToArray());
    }

    public abstract class Element
    {
        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public double Width { get; init; } = double.NaN;
        public double Height { get; init; } = double.NaN;
        public string? Tooltip { get; init; }
    }

    public sealed class Panel(Anchor anchor, Element content) : Element
    {
        public Anchor Anchor { get; } = anchor;
        public Element Content { get; } = content;
        public double Padding { get; init; } = 12;
        public double Margin { get; init; } = 16;
        public string Background { get; init; } = "#DF20242C";
        public double Radius { get; init; } = 6;
    }

    public abstract class Layout(params Element[] children) : Element
    {
        public IReadOnlyList<Element> Children { get; } = Array.AsReadOnly(children.ToArray());
        public double Spacing { get; init; } = 8;
    }

    public sealed class Row(params Element[] children) : Layout(children);
    public sealed class Column(params Element[] children) : Layout(children);

    public sealed class Label(string text) : Element
    {
        public string Text { get; set; } = text;
        public double FontSize { get; init; } = 14;
        public bool Bold { get; init; }
        public string Color { get; init; } = "#F1F4F8";
    }

    public sealed class Button(string text, Action clicked) : Element
    {
        public string Text { get; set; } = text;
        public Action Clicked { get; } = clicked;
    }

    public sealed class Toggle(string text, bool value, Action<bool>? changed = null) : Element
    {
        public string Text { get; set; } = text;
        public bool Value { get; set; } = value;
        public Action<bool>? Changed { get; } = changed;
    }

    public sealed class Slider(double value, double min, double max, Action<double>? changed = null) : Element
    {
        public double Min { get; } = min;
        public double Max { get; } = max;
        public double Value { get; set => field = Limit(value, Min, Max); } = Limit(value, min, max);
        public Action<double>? Changed { get; } = changed;
    }

    public sealed class Progress(double value, double max = 1) : Element
    {
        public double Max { get; } = max;
        public double Value { get; set => field = Limit(value, 0, Max); } = Limit(value, 0, max);
    }

    static double Limit(double value, double min, double max)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max) || min >= max)
            throw new ArgumentException("控件需要有效范围，最小值必须小于最大值。");
        return double.IsNaN(value) ? min : Math.Clamp(value, min, max);
    }

    public sealed class Input(string value, string placeholder = "", Action<string>? changed = null) : Element
    {
        public string Value { get; set; } = value;
        public string Placeholder { get; } = placeholder;
        public Action<string>? Changed { get; } = changed;
    }

    public sealed class Dropdown(string[] options, int index = 0, Action<int>? changed = null) : Element
    {
        public IReadOnlyList<string> Options { get; } = Array.AsReadOnly(options.ToArray());
        public int Index { get; set => field = Math.Clamp(value, -1, Options.Count - 1); } = Math.Clamp(index, -1, options.Length - 1);
        public Action<int>? Changed { get; } = changed;
    }
}
