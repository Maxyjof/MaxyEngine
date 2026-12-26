using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using UI = Maxy.Runtime.GameUI;
using Maxy.Runtime;
using System.Numerics;

namespace Maxy.Presentation;

/// <summary>Shared retained UI presenter for Studio and Player. The empty grid does not intercept input.</summary>
public sealed class GameCanvas : Grid
{
    static readonly IBrush TextColor = Brush.Parse("#F1F4F8");
    static readonly IBrush Surface = Brush.Parse("#181D25");
    static readonly IBrush Accent = Brush.Parse("#69C9B2");
    static readonly IBrush Stroke = Brush.Parse("#48505D");
    readonly List<Action> bindings = [];
    readonly Dictionary<Control, UI.Element> elements = [];
    readonly Dictionary<string, Control> named = new(StringComparer.Ordinal);
    readonly List<Marker> markers = [];
    readonly Dictionary<Guid, Node> targets = [];
    Document? indexedScene;
    public bool HasMarkers => markers.Count != 0;
    UI.Root? current;

    sealed class Marker(UI.Panel panel, Border view, TranslateTransform offset)
    {
        public UI.Panel Panel => panel;
        public Vector2 UV = new(.5f, .5f);
        public bool InView = true;

        public void Position(Size size)
        {
            view.IsVisible = panel.Visible && InView;
            if (!view.IsVisible) return;
            offset.X = (UV.X - .5) * size.Width + panel.X;
            offset.Y = (UV.Y - 1) * size.Height + panel.Y;
        }
    }

    public void ProjectMarkers(IGameModule module, Document scene, IPlaySession? game, Matrix4x4 camera)
    {
        if (!HasMarkers) return;
        var (visuals, session) = Playback.VisualState(scene, game);
        if (!ReferenceEquals(indexedScene, visuals))
        {
            targets.Clear();
            var inactive = visuals.InactiveIds();
            foreach (var node in visuals.Items)
                if (!inactive.Contains(node.Id)) targets[node.Id] = node;
            indexedScene = visuals;
        }
        foreach (var marker in markers)
        {
            marker.InView = false;
            if (targets.TryGetValue(marker.Panel.WorldTarget!.Value, out var node))
            {
                var matrix = module is IGizmoPose pose ? pose.GizmoMatrix(visuals, session, node) : visuals.Matrix(node);
                var world = Vector3.Transform(new Vector3(0, (float)marker.Panel.WorldHeight, 0), matrix);
                marker.InView = WorldUI.TryProject(world, camera, out marker.UV);
            }
            marker.Position(Bounds.Size);
        }
    }
    bool updating;

    public GameCanvas()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => { foreach (var marker in markers) marker.Position(Bounds.Size); };
        Resources["SliderTrackValueFill"] = Accent;
        Resources["SliderThumbBackground"] = Accent;
        Resources["CheckBoxCheckBackgroundFillChecked"] = Accent;
        Resources["ControlCornerRadius"] = new CornerRadius(4);
        Resources["TextControlThemeMinWidth"] = 0d;
        Resources["ComboBoxThemeMinWidth"] = 0d;
    }

    public Action<Exception>? CallbackError { get; set; }

    /// <summary>Route pointer input to the canvas, including empty space. The preview keeps its normal theme.</summary>
    public bool EditMode
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Background = value ? Brushes.Transparent : null;
            Focusable = value;
            KeyboardNavigation.SetTabNavigation(this, value ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
            if (value && IsKeyboardFocusWithin) Focus();
            foreach (var child in Children) child.IsHitTestVisible = !value;
        }
    }

    public Control? ControlFor(string id) => named.GetValueOrDefault(id);

    public Rect? ElementBounds(string id) => ControlFor(id) is { } view ? BoundsOf(view) : null;

    Rect? BoundsOf(Control view) =>
        view.IsEffectivelyVisible && view.Bounds.Width > 0 && view.Bounds.Height > 0 &&
        view.TranslatePoint(default, this) is Point origin ? new Rect(origin, view.Bounds.Size) : null;

    /// <summary>Select the frontmost authored element, including disabled controls, without hitting theme internals.</summary>
    public UI.Element? HitElement(Point canvasPoint)
    {
        if (!new Rect(Bounds.Size).Contains(canvasPoint)) return null;
        for (int i = Children.Count - 1; i >= 0; i--)
            if (Hit(Children[i]) is { } target) return target;
        return null;

        UI.Element? Hit(Control view)
        {
            if (BoundsOf(view) is not Rect bounds || !bounds.Contains(canvasPoint)) return null;
            if (view is Border { Child: { } content } && Hit(content) is { } child) return child;
            if (view is StackPanel stack)
                for (int i = stack.Children.Count - 1; i >= 0; i--)
                    if (Hit(stack.Children[i]) is { } item) return item;
            return elements.GetValueOrDefault(view);
        }
    }

    void ClearTree()
    {
        current = null;
        markers.Clear();
        indexedScene = null;
        targets.Clear();
        bindings.Clear();
        named.Clear();
        elements.Clear();
        Children.Clear();
    }

    public void Bind(UI.Root? root)
    {
        if (ReferenceEquals(current, root)) return;
        ClearTree();
        if (root == null) return;
        try
        {
            foreach (var panel in root.Panels)
            {
                var child = Create(panel);
                child.IsHitTestVisible = !EditMode;
                Children.Add(child);
            }
            current = root;
            Refresh();
        }
        catch
        {
            ClearTree();
            throw;
        }
    }

    bool AcceptInput => !EditMode && !updating && current != null;

    void Dispatch(Action callback)
    {
        if (!AcceptInput) return;
        try { callback(); }
        catch (Exception ex)
        {
            if (CallbackError != null) CallbackError(ex);
            else System.Diagnostics.Trace.TraceError(ex.ToString());
        }
        Refresh();
    }

    public void Refresh()
    {
        if (updating || current == null) return;
        updating = true;
        try
        {
            foreach (var update in bindings) update();
        }
        finally { updating = false; }
    }

    Control Create(UI.Element element)
    {
        Control view = element switch
        {
            UI.Panel panel => CreatePanel(panel),
            UI.Layout layout => CreateLayout(layout),
            UI.Label label => CreateLabel(label),
            UI.Button button => CreateButton(button),
            UI.Toggle toggle => CreateToggle(toggle),
            UI.Input input => CreateInput(input),
            UI.Slider slider => CreateSlider(slider),
            UI.Progress progress => CreateProgress(progress),
            UI.Dropdown dropdown => CreateDropdown(dropdown),
            _ => throw new NotSupportedException($"不支持的游戏控件 {element.GetType().Name}")
        };
        elements.Add(view, element);
        if (!string.IsNullOrEmpty(element.Id))
        {
            view.Tag = element.Id;
            named[element.Id] = view;
        }
        if (!double.IsNaN(element.Width)) view.Width = element.Width;
        if (!double.IsNaN(element.Height)) view.Height = element.Height;
        if (element.Tooltip != null) ToolTip.SetTip(view, element.Tooltip);
        bindings.Add(() =>
        {
            if (element is not UI.Panel { WorldTarget: not null } && view.IsVisible != element.Visible) view.IsVisible = element.Visible;
            if (view.IsEnabled != element.Enabled) view.IsEnabled = element.Enabled;
        });
        return view;
    }

    TranslateTransform Offset(UI.Panel panel)
    {
        // Preserve the measured anchor and available size while dragging the panel.
        var translation = new TranslateTransform(panel.X, panel.Y);
        bindings.Add(() =>
        {
            if (translation.X != panel.X) translation.X = panel.X;
            if (translation.Y != panel.Y) translation.Y = panel.Y;
        });
        return translation;
    }

    Border CreatePanel(UI.Panel panel)
    {
        if (!panel.WorldTarget.HasValue) return PanelView(panel, panel.Anchor, Offset(panel), panel.Margin);
        var translation = new TranslateTransform();
        var view = PanelView(panel, UI.Anchor.BottomCenter, translation, 0);
        var marker = new Marker(panel, view, translation);
        markers.Add(marker);
        bindings.Add(() => marker.Position(Bounds.Size));
        return view;
    }

    Border PanelView(UI.Panel panel, UI.Anchor anchor, TranslateTransform transform, double margin) => new()
    {
        Child = Create(panel.Content),
        RenderTransform = transform,
        Margin = new Thickness(margin),
        Padding = new Thickness(panel.Padding),
        Background = Brush.Parse(panel.Background),
        CornerRadius = new CornerRadius(panel.Radius),
        HorizontalAlignment = anchor switch
        {
            UI.Anchor.TopLeft or UI.Anchor.CenterLeft or UI.Anchor.BottomLeft => HorizontalAlignment.Left,
            UI.Anchor.TopRight or UI.Anchor.CenterRight or UI.Anchor.BottomRight => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        },
        VerticalAlignment = anchor switch
        {
            UI.Anchor.TopLeft or UI.Anchor.TopCenter or UI.Anchor.TopRight => VerticalAlignment.Top,
            UI.Anchor.BottomLeft or UI.Anchor.BottomCenter or UI.Anchor.BottomRight => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Center
        }
    };

    StackPanel CreateLayout(UI.Layout group)
    {
        var stack = new StackPanel
        {
            Orientation = group is UI.Row ? Orientation.Horizontal : Orientation.Vertical,
            Spacing = group.Spacing
        };
        foreach (var child in group.Children) stack.Children.Add(Create(child));
        return stack;
    }

    TextBlock CreateLabel(UI.Label label)
    {
        var text = new TextBlock
        {
            Foreground = Brush.Parse(label.Color), FontSize = label.FontSize,
            FontWeight = label.Bold ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        bindings.Add(() => { if (text.Text != label.Text) text.Text = label.Text; });
        return text;
    }

    static T Field<T>(T field) where T : TemplatedControl
    {
        field.FontSize = 13;
        field.Foreground = TextColor;
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        field.VerticalAlignment = VerticalAlignment.Center;
        field.MinHeight = field.MinWidth = 0;
        field.Height = 30;
        field.CornerRadius = new(4);
        return field;
    }

    Button CreateButton(UI.Button button)
    {
        var view = Field(new Button
        {
            Background = Brush.Parse("#3B638F"), BorderThickness = default,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new(12,0)
        });
        view.Click += (_, _) => Dispatch(button.Clicked);
        bindings.Add(() => { if (!Equals(view.Content, button.Text)) view.Content = button.Text; });
        return view;
    }

    CheckBox CreateToggle(UI.Toggle toggle)
    {
        var view = Field(new CheckBox { Padding = new(6,0,0,0) });
        view.IsCheckedChanged += (_, _) =>
        {
            if (!AcceptInput || toggle.Value == view.IsChecked) return;
            toggle.Value = view.IsChecked == true;
            Dispatch(() => toggle.Changed?.Invoke(toggle.Value));
        };
        bindings.Add(() =>
        {
            if (!Equals(view.Content, toggle.Text)) view.Content = toggle.Text;
            if (view.IsChecked != toggle.Value) view.IsChecked = toggle.Value;
        });
        return view;
    }

    Slider CreateSlider(UI.Slider slider)
    {
        // Fluent centers the thumb in a 40-DIP track. Field's 30-DIP box clips its bottom.
        var view = new Slider
        {
            Minimum = slider.Min, Maximum = slider.Max, MinWidth = 80, MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center
        };
        view.ValueChanged += (_, _) =>
        {
            if (!AcceptInput || slider.Value == view.Value) return;
            slider.Value = view.Value;
            Dispatch(() => slider.Changed?.Invoke(slider.Value));
        };
        bindings.Add(() => { if (view.Value != slider.Value) view.Value = slider.Value; });
        return view;
    }

    ProgressBar CreateProgress(UI.Progress progress)
    {
        var view = new ProgressBar
        {
            Maximum = progress.Max, Height = 6, MinHeight = 0, MinWidth = 48, CornerRadius = new(3),
            Background = Stroke, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center
        };
        bindings.Add(() => { if (view.Value != progress.Value) view.Value = progress.Value; });
        return view;
    }

    TextBox CreateInput(UI.Input input)
    {
        var view = Field(new TextBox
        {
            PlaceholderText = input.Placeholder, Background = Surface, BorderBrush = Stroke,
            Padding = new(8,0), VerticalContentAlignment = VerticalAlignment.Center
        });
        view.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || !AcceptInput || input.Value == view.Text) return;
            input.Value = view.Text ?? "";
            Dispatch(() => input.Changed?.Invoke(input.Value));
        };
        bindings.Add(() => { if (view.Text != input.Value) view.Text = input.Value; });
        return view;
    }

    ComboBox CreateDropdown(UI.Dropdown dropdown)
    {
        var view = Field(new ComboBox
        {
            ItemsSource = dropdown.Options, Background = Surface, BorderBrush = Stroke,
            Padding = new(8,0), VerticalContentAlignment = VerticalAlignment.Center
        });
        view.SelectionChanged += (_, _) =>
        {
            if (!AcceptInput || dropdown.Index == view.SelectedIndex) return;
            dropdown.Index = view.SelectedIndex;
            Dispatch(() => dropdown.Changed?.Invoke(dropdown.Index));
        };
        bindings.Add(() => { if (view.SelectedIndex != dropdown.Index) view.SelectedIndex = dropdown.Index; });
        return view;
    }
}
