using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using UI = Maxy.Runtime.GameUI;
using Maxy.Runtime;
using System.Numerics;

namespace Maxy.Presentation;

/// <summary>Shared retained UI presenter for Studio and Player. The empty grid does not intercept input.</summary>
public sealed partial class GameCanvas : Grid
{
    static readonly IBrush TextColor = Brush.Parse("#F1F4F8");
    static readonly IBrush Surface = Brush.Parse("#181D25");
    static readonly IBrush Accent = Brush.Parse("#69C9B2");
    static readonly IBrush Stroke = Brush.Parse("#48505D");
    // A root is a snapshot of membership. A panel object owns its live controls and callbacks.
    sealed class PanelState(UI.Panel model)
    {
        public UI.Panel Model => model;
        public Control View = null!;
        public readonly List<Action> Bindings = [];
        public readonly List<(Control View, UI.Element Model)> Controls = [];
        public readonly List<Marker> Markers = [];
    }

    readonly List<PanelState> panels = [];
    readonly Dictionary<Control, UI.Element> elements = [];
    readonly Dictionary<string, Control> named = new(StringComparer.Ordinal);
    readonly List<Marker> markers = [];
    readonly Dictionary<Guid, Node> targets = [];
    Document? indexedScene;
    public string? ProjectRoot { get; set; }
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

    internal bool EnabledInTree(UI.Element element) =>
        elements.Any(pair => pair.Value == element && pair.Key.IsEffectivelyEnabled);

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
            if (view is ScrollViewer { Content: Control body } && Hit(body) is { } scrolled) return scrolled;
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
        panels.Clear();
        named.Clear();
        elements.Clear();
        Children.Clear();
    }

    public void Bind(UI.Root? root)
    {
        if (ReferenceEquals(current, root)) return;
        if (root == null) { ClearTree(); return; }
        current = null; // Suppress input events during visual-tree changes.
        try
        {
            var available = new Dictionary<UI.Panel, Queue<PanelState>>(ReferenceEqualityComparer.Instance);
            foreach (var state in panels)
            {
                if (!available.TryGetValue(state.Model, out var occurrences))
                    available[state.Model] = occurrences = new();
                occurrences.Enqueue(state);
            }
            panels.Clear();
            elements.Clear();
            named.Clear();
            markers.Clear();
            foreach (var panel in root.Panels)
            {
                if (!available.TryGetValue(panel, out var queue) || !queue.TryDequeue(out var state))
                {
                    state = new(panel);
                    state.View = Create(panel, state);
                    state.View.IsHitTestVisible = !EditMode;
                }
                panels.Add(state);
                markers.AddRange(state.Markers);
                foreach (var (view, model) in state.Controls)
                {
                    elements.Add(view, model);
                    if (!string.IsNullOrEmpty(model.Id)) named[model.Id] = view;
                }
            }
            if (!HasMarkers) { targets.Clear(); indexedScene = null; }

            // Keep unchanged views attached so text focus, caret and pointer capture survive.
            for (int i = Children.Count - 1; i >= 0; --i)
                if (!elements.ContainsKey(Children[i])) Children.RemoveAt(i);
            for (int i = 0; i < panels.Count; i++)
            {
                var view = panels[i].View;
                if (i < Children.Count && ReferenceEquals(Children[i], view)) continue;
                if (view.Parent == null) Children.Insert(i, view);
                else Children.Move(Children.IndexOf(view), i);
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

    bool AcceptInput(Control sender) => !EditMode && !updating && current != null && elements.ContainsKey(sender);

    void Dispatch(Control view, Action callback)
    {
        if (!AcceptInput(view)) return;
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
            foreach (var panel in panels)
                foreach (var update in panel.Bindings) update();
        }
        finally { updating = false; }
    }

    Control Create(UI.Element element, PanelState state)
    {
        Control view = element switch
        {
            UI.Panel panel => CreatePanel(panel, state),
            UI.VirtualList list => CreateVirtualList(list, state),
            UI.Scroll scroll => new ScrollViewer
            {
                Height = 160, Content = CreateLayout(scroll, state),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            },
            UI.Image image => CreateImage(image),
            UI.Layout layout => CreateLayout(layout, state),
            UI.Label label => CreateLabel(label, state),
            UI.Button button => CreateButton(button, state),
            UI.Toggle toggle => CreateToggle(toggle, state),
            UI.Input input => CreateInput(input, state),
            UI.Slider slider => CreateSlider(slider, state),
            UI.Progress progress => CreateProgress(progress, state),
            UI.Dropdown dropdown => CreateDropdown(dropdown, state),
            _ => throw new NotSupportedException($"不支持的游戏控件 {element.GetType().Name}")
        };
        state.Controls.Add((view, element));
        if (!string.IsNullOrEmpty(element.Id)) view.Tag = element.Id;
        if (!double.IsNaN(element.Width)) view.Width = element.Width;
        if (!double.IsNaN(element.Height)) view.Height = element.Height;
        if (element.Tooltip != null) ToolTip.SetTip(view, element.Tooltip);
        var motion = Motion(view, element);
        state.Bindings.Add(() =>
        {
            if (motion != null) motion();
            else if (element is not UI.Panel { WorldTarget: not null } && view.IsVisible != element.Visible) view.IsVisible = element.Visible;
            if (view.IsEnabled != element.Enabled) view.IsEnabled = element.Enabled;
        });
        return view;
    }

    TranslateTransform Offset(UI.Panel panel, PanelState state)
    {
        // Preserve the measured anchor and available size while dragging the panel.
        var translation = new TranslateTransform(panel.X, panel.Y);
        state.Bindings.Add(() =>
        {
            if (translation.X != panel.X) translation.X = panel.X;
            if (translation.Y != panel.Y) translation.Y = panel.Y;
        });
        return translation;
    }

    Border CreatePanel(UI.Panel panel, PanelState state)
    {
        if (!panel.WorldTarget.HasValue) return PanelView(panel, panel.Anchor, Offset(panel, state), panel.Margin, state);
        var translation = new TranslateTransform();
        var view = PanelView(panel, UI.Anchor.BottomCenter, translation, 0, state);
        var marker = new Marker(panel, view, translation);
        state.Markers.Add(marker);
        state.Bindings.Add(() => marker.Position(Bounds.Size));
        return view;
    }

    Border PanelView(UI.Panel panel, UI.Anchor anchor, TranslateTransform transform, double margin, PanelState state) => new()
    {
        Child = Create(panel.Content, state),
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

    // Shared between all instances in this canvas, released with the last attached control.
    readonly Dictionary<string, (Bitmap Bitmap, int Users)> images = new(StringComparer.OrdinalIgnoreCase);

    ScrollViewer CreateVirtualList(UI.VirtualList list, PanelState state)
    {
        var content = new Canvas { MinWidth = 96 };
        var viewer = new ScrollViewer
        {
            Content = content, Height = 180, Focusable = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var highlight = Brush.Parse("#35597C");
        var odd = Brush.Parse("#182631");
        var even = Brush.Parse("#1E2D3A");
        (int Start, int End) previous = (-1, -1);
        long version = -1;
        double width = -1;
        int selected = -1;

        void Activate(int index)
        {
            if (!AcceptInput(viewer) || index < 0 || index >= list.Count || !list.Enabled || !list.Visible) return;
            list.SelectedIndex = index;
            Dispatch(viewer, () => list.Activated?.Invoke(index));
        }

        Button NewRow()
        {
            var label = new TextBlock
            {
                FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = TextColor, VerticalAlignment = VerticalAlignment.Center
            };
            var button = new Button
            {
                Height = list.RowHeight, MinHeight = 0, MinWidth = 0, Padding = new(9, 0, 14, 0),
                BorderThickness = default, CornerRadius = default, Content = label, Focusable = false,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            button.Click += (_, _) =>
            {
                if (button.Parent == content && button.Tag is int index)
                {
                    viewer.Focus();
                    Activate(index);
                }
            };
            return button;
        }

        void Realize()
        {
            var height = list.Count * list.RowHeight;
            if (content.Height != height) content.Height = height;
            var window = list.Window(viewer.Offset.Y, viewer.Viewport.Height);
            if (window == previous && width == viewer.Viewport.Width && version == list.Revision &&
                selected == list.SelectedIndex) return;
            var read = version != list.Revision;
            version = list.Revision;
            previous = window;
            selected = list.SelectedIndex;
            width = viewer.Viewport.Width;
            var length = window.End - window.Start;
            while (content.Children.Count > length) content.Children.RemoveAt(content.Children.Count - 1);
            while (content.Children.Count < length) content.Children.Add(NewRow());
            for (var index = window.Start; index < window.End; index++)
            {
                // Map nearby positions onto the same slots when scrolling one row.
                int slot = index % length;
                var button = (Button)content.Children[slot];
                if (button.Tag is not int old || index != old || read)
                {
                    // A press begun before recycling must not activate an unrelated item on release.
                    if (button.IsPressed) content.Children[slot] = button = NewRow();
                    button.Tag = index;
                    Canvas.SetTop(button, index * list.RowHeight);
                    var label = (TextBlock)button.Content!;
                    try { label.Text = list.TextAt(index) ?? ""; }
                    catch (Exception e)
                    {
                        label.Text = "—";
                        if (CallbackError != null) CallbackError(e);
                        else System.Diagnostics.Trace.TraceError(e.ToString());
                    }
                }
                button.Width = width;
                button.Background = index == selected ? highlight : (index % 2 == 0 ? even : odd);
            }
        }

        viewer.ScrollChanged += (_, _) => Realize();
        viewer.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (!AcceptInput(viewer) || list.Count == 0 || e.KeyModifiers != KeyModifiers.None) return;
            int index = list.SelectedIndex;
            switch (e.Key)
            {
                case Key.Home: index = 0; break;
                case Key.End: index = list.Count - 1; break;
                case Key.Up: index = Math.Max(0, index - 1); break;
                case Key.Down: index = Math.Min(list.Count - 1, index + 1); break;
                case Key.Enter: Activate(index); e.Handled = true; return;
                default: return;
            }
            e.Handled = true;
            list.SelectedIndex = index;
            double top = index * list.RowHeight;
            var y = viewer.Offset.Y;
            if (top < y) y = top;
            else if (top + list.RowHeight > y + viewer.Viewport.Height)
                y = top + list.RowHeight - viewer.Viewport.Height;
            viewer.Offset = new(0, y);
            Realize();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        state.Bindings.Add(Realize);
        return viewer;
    }

    Control CreateImage(UI.Image image)
    {
        var view = new ImageView(image.Slice);
        var path = image.ImagePath;
        view.AttachedToVisualTree += (_, _) =>
        {
            if (string.IsNullOrEmpty(path) || ProjectRoot == null) return;
            try
            {
                if (!images.TryGetValue(path, out var cached))
                {
                    using var file = UiImages.Open(ProjectRoot, path, image.Slice);
                    cached = (new Bitmap(file), 0);
                }
                var pixels = cached.Bitmap.PixelSize;
                if (image.Slice < 0 || image.Slice > (Math.Min(pixels.Width, pixels.Height) - 1) / 2)
                    throw new InvalidDataException("九宫格边宽必须小于图片短边的一半。");
                images[path] = (cached.Bitmap, cached.Users + 1);
                view.Source = cached.Bitmap;
                view.InvalidateMeasure();
                view.InvalidateVisual();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                ToolTip.SetTip(view, ex.Message);
                CallbackError?.Invoke(ex);
            }
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            if (view.Source == null || !images.TryGetValue(path, out var cached)) return;
            view.Source = null;
            if (cached.Users > 1) images[path] = (cached.Bitmap, cached.Users - 1);
            else { images.Remove(path); cached.Bitmap.Dispose(); }
        };
        return view;
    }

    sealed class ImageView(int slice) : Control
    {
        public Bitmap? Source;
        protected override Size MeasureOverride(Size available)
        {
            if (Source == null) return new Size(80, 60);
            var size = Source.PixelSize;
            var scale = Math.Min(1, Math.Min(available.Width / size.Width, available.Height / size.Height));
            return new Size(size.Width * scale, size.Height * scale);
        }

        public override void Render(DrawingContext context)
        {
            var size = Bounds.Size;
            if (size.Width <= 0 || size.Height <= 0) return;
            if (Source is not { } bitmap)
            {
                var pen = new Pen(Stroke, 1);
                var rect = new Rect(size);
                context.DrawRectangle(Surface, pen, rect);
                context.DrawLine(pen, rect.TopLeft, rect.BottomRight);
                context.DrawLine(pen, rect.BottomLeft, rect.TopRight);
                return;
            }
            var src = bitmap.Size;
            if (slice == 0)
            {
                var scale = Math.Min(size.Width / src.Width, size.Height / src.Height);
                double w = src.Width * scale, h = src.Height * scale;
                context.DrawImage(bitmap, new Rect(src), new Rect((size.Width - w) / 2, (size.Height - h) / 2, w, h));
                return;
            }
            // Source rectangles use DIPs, but authored borders use source pixels.
            double x = src.Width * slice / bitmap.PixelSize.Width, y = src.Height * slice / bitmap.PixelSize.Height;
            double edge = Math.Min(slice, Math.Min(size.Width, size.Height) / 2);
            ReadOnlySpan<double> sx = [0, x, src.Width - x, src.Width];
            ReadOnlySpan<double> sy = [0, y, src.Height - y, src.Height];
            ReadOnlySpan<double> dx = [0, edge, size.Width - edge, size.Width];
            ReadOnlySpan<double> dy = [0, edge, size.Height - edge, size.Height];
            for (int j = 0; j < 3; j++)
                for (int i = 0; i < 3; i++)
                {
                    var dst = new Rect(dx[i], dy[j], dx[i+1] - dx[i], dy[j+1] - dy[j]);
                    if (dst.Width <= 0 || dst.Height <= 0) continue;
                    context.DrawImage(bitmap, new Rect(sx[i], sy[j], sx[i+1] - sx[i], sy[j+1] - sy[j]), dst);
                }
        }
    }

    StackPanel CreateLayout(UI.Layout group, PanelState state)
    {
        var stack = new StackPanel
        {
            Orientation = group is UI.Row ? Orientation.Horizontal : Orientation.Vertical,
            Spacing = group.Spacing
        };
        foreach (var child in group.Children) stack.Children.Add(Create(child, state));
        return stack;
    }

    TextBlock CreateLabel(UI.Label label, PanelState state)
    {
        var text = new TextBlock
        {
            Foreground = Brush.Parse(label.Color), FontSize = label.FontSize,
            FontWeight = label.Bold ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        state.Bindings.Add(() => { if (text.Text != label.Text) text.Text = label.Text; });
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

    Button CreateButton(UI.Button button, PanelState state)
    {
        var view = Field(new Button
        {
            Background = Brush.Parse("#3B638F"), BorderThickness = default,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new(12,0)
        });
        view.Click += (_, _) => Dispatch(view, button.Clicked);
        state.Bindings.Add(() => { if (!Equals(view.Content, button.Text)) view.Content = button.Text; });
        return view;
    }

    CheckBox CreateToggle(UI.Toggle toggle, PanelState state)
    {
        var view = Field(new CheckBox { Padding = new(6,0,0,0) });
        view.IsCheckedChanged += (_, _) =>
        {
            if (!AcceptInput(view) || toggle.Value == view.IsChecked) return;
            toggle.Value = view.IsChecked == true;
            Dispatch(view, () => toggle.Changed?.Invoke(toggle.Value));
        };
        state.Bindings.Add(() =>
        {
            if (!Equals(view.Content, toggle.Text)) view.Content = toggle.Text;
            if (view.IsChecked != toggle.Value) view.IsChecked = toggle.Value;
        });
        return view;
    }

    Slider CreateSlider(UI.Slider slider, PanelState state)
    {
        // Fluent centers the thumb in a 40-DIP track. Field's 30-DIP box clips its bottom.
        var view = new Slider
        {
            Minimum = slider.Min, Maximum = slider.Max, MinWidth = 80, MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center
        };
        view.ValueChanged += (_, _) =>
        {
            if (!AcceptInput(view) || slider.Value == view.Value) return;
            slider.Value = view.Value;
            Dispatch(view, () => slider.Changed?.Invoke(slider.Value));
        };
        state.Bindings.Add(() => { if (view.Value != slider.Value) view.Value = slider.Value; });
        return view;
    }

    ProgressBar CreateProgress(UI.Progress progress, PanelState state)
    {
        var view = new ProgressBar
        {
            Maximum = progress.Max, Height = 6, MinHeight = 0, MinWidth = 48, CornerRadius = new(3),
            Background = Stroke, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center
        };
        state.Bindings.Add(() => { if (view.Value != progress.Value) view.Value = progress.Value; });
        return view;
    }

    TextBox CreateInput(UI.Input input, PanelState state)
    {
        var view = Field(new TextBox
        {
            PlaceholderText = input.Placeholder, Background = Surface, BorderBrush = Stroke,
            Padding = new(8,0), VerticalContentAlignment = VerticalAlignment.Center
        });
        view.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || !AcceptInput(view) || input.Value == view.Text) return;
            input.Value = view.Text ?? "";
            Dispatch(view, () => input.Changed?.Invoke(input.Value));
        };
        state.Bindings.Add(() => { if (view.Text != input.Value) view.Text = input.Value; });
        return view;
    }

    ComboBox CreateDropdown(UI.Dropdown dropdown, PanelState state)
    {
        var view = Field(new ComboBox
        {
            ItemsSource = dropdown.Options, Background = Surface, BorderBrush = Stroke,
            Padding = new(8,0), VerticalContentAlignment = VerticalAlignment.Center
        });
        view.SelectionChanged += (_, _) =>
        {
            if (!AcceptInput(view) || dropdown.Index == view.SelectedIndex) return;
            dropdown.Index = view.SelectedIndex;
            Dispatch(view, () => dropdown.Changed?.Invoke(dropdown.Index));
        };
        state.Bindings.Add(() => { if (view.SelectedIndex != dropdown.Index) view.SelectedIndex = dropdown.Index; });
        return view;
    }
}
