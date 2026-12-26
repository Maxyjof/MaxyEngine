using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Maxy.Studio;

/// <summary>Shared palette for the editor chrome and Avalonia Fluent controls.</summary>
internal static class EditorTheme
{
    internal const string Panel = "383838", Inset = "2A2A2A", Seam = "202020", ButtonFace = "505154";
    internal const string Text = "E5E7EB", Secondary = "BFC4CC", Accent = "8EBEFA", Selection = "3D6186";
    internal const double ControlFont = 12;
    internal static readonly CornerRadius ControlRadius = new(2);

    // Override the dynamic keys used by Avalonia 12 Fluent templates. Local control
    // values (e.g. active view tabs, Play, validation) remain in charge at rest.
    internal static void Install(Application app)
    {
        app.Styles.Add(new FluentTheme());
        var resources = app.Resources;
        void Paint(string rgb, params string[] keys)
        {
            var brush = new ImmutableSolidColorBrush(Color.Parse("#" + rgb));
            foreach (var key in keys) resources[key] = brush;
        }

        // Match menu typography to numeric fields, including detached popups.
        void Font<T>() where T : TemplatedControl
        {
            var style = new Style(x => x.OfType<T>());
            style.Setters.Add(new Setter(TemplatedControl.FontSizeProperty, ControlFont));
            app.Styles.Add(style);
        }
        Font<MenuItem>();
        Font<ComboBox>();
        Font<ComboBoxItem>();
        Font<TextBox>();
        Font<CheckBox>();
        Font<Button>();

        resources["ControlCornerRadius"] = ControlRadius;
        resources["OverlayCornerRadius"] = new CornerRadius(3);
        resources["TextControlBorderThemeThickness"] = new Thickness(1);
        resources["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        resources["TextControlThemePadding"] = new Thickness(6, 2);
        resources["TextControlThemeMinHeight"] = 24d;
        resources["TextControlThemeMinWidth"] = 0d;
        resources["ComboBoxMinHeight"] = 24d;
        resources["ComboBoxThemeMinWidth"] = 0d;
        resources["ComboBoxPadding"] = new Thickness(7, 2);
        resources["ComboBoxItemThemePadding"] = new Thickness(9, 4);
        resources["ComboBoxDropdownBorderPadding"] = new Thickness(2);
        resources["ComboBoxDropdownContentMargin"] = new Thickness(0);
        resources["MenuFlyoutItemThemePaddingNarrow"] = new Thickness(8, 4);
        resources["MenuFlyoutPresenterThemePadding"] = new Thickness(2, 3);
        resources["MenuIconPresenterMargin"] = new Thickness(0, 0, 9, 0);
        resources["MenuInputGestureTextMargin"] = new Thickness(26, 0, 0, 0);
        resources["ToolTipContentThemeFontSize"] = ControlFont;
        resources["ToolTipBorderThemePadding"] = new Thickness(8, 5);
        resources["ToolTipContentMaxWidth"] = 460d;
        resources["ScrollBarSize"] = 12d;

        Paint(Text, "ButtonForeground", "TextControlForeground", "ComboBoxForeground", "ComboBoxItemForeground",
            "MenuFlyoutItemForeground", "ToolTipForeground", "CheckBoxForegroundChecked", "CheckBoxForegroundUnchecked");
        Paint(Secondary, "ComboBoxDropDownGlyphForeground", "MenuFlyoutItemKeyboardAcceleratorTextForeground",
            "ScrollBarButtonArrowForeground", "MenuFlyoutSubItemChevron");
        Paint("FFFFFF", "ButtonForegroundPointerOver", "ButtonForegroundPressed", "TextControlForegroundFocused",
            "TextControlForegroundPointerOver", "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundPointerOver",
            "ComboBoxItemForegroundSelectedPointerOver", "MenuFlyoutItemForegroundPointerOver",
            "MenuFlyoutItemKeyboardAcceleratorTextForegroundPointerOver", "MenuFlyoutSubItemChevronPointerOver",
            "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver");
        Paint("969DA6", "TextControlPlaceholderForeground", "ComboBoxPlaceHolderForeground");
        resources["TextControlPlaceholderOpacity"] = 1d;
        Paint("90959B", "ButtonForegroundDisabled", "ComboBoxForegroundDisabled", "ComboBoxItemForegroundDisabled",
            "ComboBoxDropDownGlyphForegroundDisabled", "TextControlForegroundDisabled", "MenuFlyoutItemForegroundDisabled",
            "MenuFlyoutItemKeyboardAcceleratorTextForegroundDisabled", "CheckBoxForegroundCheckedDisabled",
            "CheckBoxForegroundUncheckedDisabled");
        Paint("313235", "ButtonBackgroundDisabled", "ComboBoxBackgroundDisabled", "TextControlBackgroundDisabled");
        Paint("3B3D40", "ButtonBorderBrushDisabled", "TextControlBorderBrushDisabled", "ComboBoxBorderBrushDisabled");

        // A transparent resting stroke keeps icon-only and hierarchy buttons flat.
        Paint("00000000", "ButtonBorderBrush");
        Paint(ButtonFace, "ButtonBackground");
        Paint("62666B", "ButtonBackgroundPointerOver");
        Paint("45494E", "ButtonBackgroundPressed", "SystemControlHighlightListMediumBrush");
        Paint("6F7783", "ButtonBorderBrushPointerOver", "TextControlBorderBrushPointerOver", "ComboBoxBorderBrushPointerOver");
        Paint("28292C", "TextControlBackground", "ComboBoxBackground", "ComboBoxBackgroundUnfocused",
            "CheckBoxCheckBackgroundFillUnchecked");
        Paint("303338", "TextControlBackgroundPointerOver", "ComboBoxBackgroundPointerOver");
        Paint(Seam, "TextControlBorderBrush", "ComboBoxBorderBrush", "TextControlBackgroundFocused");
        Paint(Accent, "TextControlBorderBrushFocused", "ComboBoxBackgroundBorderBrushFocused", "ButtonBorderBrushPressed",
            "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", "SliderThumbBackgroundPointerOver");
        Paint("FF8D82", "SystemControlErrorTextForegroundBrush");
        Paint("707782", "CheckBoxCheckBackgroundStrokeUnchecked");
        Paint("447EBC", "CheckBoxCheckBackgroundFillChecked", "SliderTrackValueFill", "ScrollBarThumbFillPressed");
        Paint("5B9ADF", "SliderThumbBackground", "CheckBoxCheckBackgroundFillCheckedPointerOver", "SliderTrackValueFillPointerOver");

        Paint("333538", "MenuFlyoutPresenterBackground", "ComboBoxDropDownBackground", "FlyoutPresenterBackground");
        Paint("191A1C", "MenuFlyoutPresenterBorderBrush", "ComboBoxDropDownBorderBrush", "FlyoutBorderThemeBrush");
        Paint("232529", "ToolTipBackground");
        Paint("5B6067", "ToolTipBorderBrush");
        Paint("494D52", "SystemControlHighlightListLowBrush");
        Paint(Selection, "TextControlSelectionHighlightColor", "ComboBoxItemBackgroundSelected",
            "SystemControlHighlightListAccentLowBrush");
        Paint("406B98", "MenuFlyoutItemBackgroundPointerOver", "ComboBoxItemBackgroundPointerOver",
            "ComboBoxItemBackgroundSelectedPointerOver", "SystemControlHighlightListAccentMediumBrush");
        Paint("2E5073", "MenuFlyoutItemBackgroundPressed", "ComboBoxItemBackgroundPressed",
            "ComboBoxItemBackgroundSelectedPressed", "SystemControlHighlightListAccentHighBrush");
        Paint("343639", "ScrollBarBackgroundPointerOver", "ScrollBarTrackFillPointerOver");
        Paint("757A82", "ScrollBarPanningThumbBackground", "ScrollBarThumbBackgroundColor");
        Paint("A0A7AE", "ScrollBarThumbFillPointerOver");
    }
}
