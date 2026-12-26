using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using UI = Maxy.Runtime.GameUI;

namespace Maxy.Presentation;

/// <summary>Shared retained UI presenter for Studio and Player. The empty grid does not intercept input.</summary>
public sealed class GameCanvas : Grid
{
    static readonly IBrush TextColor = Brush.Parse("#F1F4F8");
    static readonly IBrush Surface = Brush.Parse("#181D25");
    static readonly IBrush Accent = Brush.Parse("#69C9B2");
    static readonly IBrush Stroke = Brush.Parse("#48505D");
    readonly List<Action> bindings = [];
    UI.Root? current;
    bool updating;

    public GameCanvas()
    {
        ClipToBounds = true;
        Resources["SliderTrackValueFill"] = Accent;
        Resources["SliderThumbBackground"] = Accent;
        Resources["CheckBoxCheckBackgroundFillChecked"] = Accent;
        Resources["ControlCornerRadius"] = new CornerRadius(4);
        Resources["TextControlThemeMinWidth"] = 0d;
        Resources["ComboBoxThemeMinWidth"] = 0d;
    }

    public Action<Exception>? CallbackError { get; set; }

    public void Bind(UI.Root? root)
    {
        if (ReferenceEquals(current, root)) return;
        current = null;
        bindings.Clear();
        Children.Clear();
        if (root == null) return;
        try
        {
            foreach (var panel in root.Panels) Children.Add(Create(panel));
            current = root;
            Refresh();
        }
        catch
        {
            current = null;
            bindings.Clear();
            Children.Clear();
            throw;
        }
    }

    void Dispatch(Action callback)
    {
        if (updating || current == null) return;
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
        if (!double.IsNaN(element.Width)) view.Width = element.Width;
        if (!double.IsNaN(element.Height)) view.Height = element.Height;
        if (element.Tooltip != null) ToolTip.SetTip(view, element.Tooltip);
        bindings.Add(() =>
        {
            if (view.IsVisible != element.Visible) view.IsVisible = element.Visible;
            if (view.IsEnabled != element.Enabled) view.IsEnabled = element.Enabled;
        });
        return view;
    }

    Border CreatePanel(UI.Panel panel) => new()
    {
        Child = Create(panel.Content),
        Margin = new Thickness(panel.Margin),
        Padding = new Thickness(panel.Padding),
        Background = Brush.Parse(panel.Background),
        CornerRadius = new CornerRadius(panel.Radius),
        HorizontalAlignment = panel.Anchor switch
        {
            UI.Anchor.TopLeft or UI.Anchor.CenterLeft or UI.Anchor.BottomLeft => HorizontalAlignment.Left,
            UI.Anchor.TopRight or UI.Anchor.CenterRight or UI.Anchor.BottomRight => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        },
        VerticalAlignment = panel.Anchor switch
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
            HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new(12,0)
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
            if (updating || toggle.Value == view.IsChecked) return;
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
        var view = Field(new Slider { Minimum = slider.Min, Maximum = slider.Max });
        view.MinWidth = 80;
        view.ValueChanged += (_, _) =>
        {
            if (updating || slider.Value == view.Value) return;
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
            if (e.Property != TextBox.TextProperty || updating || input.Value == view.Text) return;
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
            if (updating || dropdown.Index == view.SelectedIndex) return;
            dropdown.Index = view.SelectedIndex;
            Dispatch(() => dropdown.Changed?.Invoke(dropdown.Index));
        };
        bindings.Add(() => { if (view.SelectedIndex != dropdown.Index) view.SelectedIndex = dropdown.Index; });
        return view;
    }
}
