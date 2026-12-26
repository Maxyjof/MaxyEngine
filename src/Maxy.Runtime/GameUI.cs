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

        /// <summary>Looks up an authored control by stable ID. Cache frequent lookups in OnUiReady.</summary>
        public T? Find<T>(string id) where T : Element
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            foreach (var panel in Panels)
                if (Visit(panel) is T match) return match;
            return null;

            T? Visit(Element element)
            {
                if (element.Id == id && element is T result) return result;
                if (element is Panel panel) return Visit(panel.Content);
                if (element is Layout layout)
                    foreach (var child in layout.Children)
                        if (Visit(child) is T found) return found;
                return null;
            }
        }

        public static Root? Combine(Root? first, Root? second) =>
            first == null ? second : second == null ? first : new Root([.. first.Panels, .. second.Panels]);
    }

    public abstract class Element
    {
        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        string id = "";
        public string Id { get => id; init => id = value; }
        double width = double.NaN, height = double.NaN;
        string? tooltip;
        public double Width { get => width; init => width = value; }
        public double Height { get => height; init => height = value; }
        public string? Tooltip { get => tooltip; init => tooltip = value; }

        public int FadeMs { get; private set; }
        internal void Apply(UiNode node)
        {
            FadeMs = node.FadeMs;
            id = node.Id;
            Visible = node.Visible;
            Enabled = node.Enabled;
            width = node.Width ?? double.NaN;
            height = node.Height ?? double.NaN;
            tooltip = node.Tooltip.Length == 0 ? null : node.Tooltip;
        }
    }

    public sealed class Panel(Anchor anchor, Element content) : Element
    {
        public Anchor Anchor { get; } = anchor;
        /// <summary>Pin the panel's bottom center to this object's local Y axis. Null uses screen anchors.</summary>
        public Guid? WorldTarget { get; init; }
        public double WorldHeight { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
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

    /// <summary>Vertical scroll viewport. Set Height explicitly or use the 160 DIP default.</summary>
    public sealed class Scroll(params Element[] children) : Layout(children);

    /// <summary>Fixed-height, lazily evaluated text rows. Indices are zero-based. A click or Enter activates the selected row.</summary>
    public sealed class VirtualList : Element
    {
        public VirtualList(int count, Func<int, string> textAt, Action<int>? activated = null, double rowHeight = 30)
        {
            if (!double.IsFinite(rowHeight) || rowHeight < 20 || rowHeight > 1024)
                throw new ArgumentOutOfRangeException(nameof(rowHeight));
            RowHeight = rowHeight;
            TextAt = textAt ?? throw new ArgumentNullException(nameof(textAt));
            Activated = activated;
            Count = count;
        }

        public double RowHeight { get; }
        public Func<int, string> TextAt { get; }
        public Action<int>? Activated { get; }
        public int Count
        {
            get;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                if (field == value) return;
                field = value;
                if (SelectedIndex >= value) SelectedIndex = -1;
                InvalidateRows();
            }
        }
        public int SelectedIndex { get; set => field = Math.Clamp(value, -1, Count - 1); } = -1;
        public long Revision { get; private set; }

        /// <summary>Call after editing or reordering the data source without changing its count.</summary>
        public void InvalidateRows() => Revision++;

        /// <summary>Half-open range of intersecting rows plus one buffered row at each end.</summary>
        public (int Start, int End) Window(double offset, double viewport)
        {
            if (Count == 0 || !(viewport > 0) || !double.IsFinite(viewport) || !double.IsFinite(offset)) return (0, 0);
            offset = Math.Clamp(offset, 0, Math.Max(0, Count * RowHeight - viewport));
            return ((int)Math.Max(0, Math.Floor(offset / RowHeight) - 1),
                    (int)Math.Min(Count, Math.Ceiling((offset + viewport) / RowHeight) + 1));
        }
    }

    /// <summary>PNG under UI/. Slice is a uniform border thickness in source pixels, or zero to preserve aspect.</summary>
    public sealed class Image(string imagePath, int slice = 0) : Element
    {
        public string ImagePath { get; } = imagePath;
        public int Slice { get; } = slice;
    }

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
