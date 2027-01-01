using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using Palette = AtlasForge.Theme;
using Path = Avalonia.Controls.Shapes.Path;

namespace AtlasForge;

/// <summary>Helpers for building Avalonia controls that match AtlasForge.</summary>
public static class Ui
{
    /// <summary>Creates a single line of text. Long text ends with an ellipsis.</summary>
    /// <param name="s">Text to show.</param>
    /// <param name="size">Font size in device-independent pixels.</param>
    /// <param name="color">Text brush. Defaults to Theme.Text.</param>
    /// <param name="bold">Use a heavier font for emphasis.</param>
    public static TextBlock T(
        string s,
        double size = UiMetrics.BodyFont,
        IBrush? color = null,
        bool bold = false
    ) =>
        new()
        {
            Text = s,
            Foreground = color ?? Text,
            FontSize = size,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

    /// <summary>Places controls side by side.</summary>
    /// <param name="gap">Space between controls.</param>
    /// <param name="children">Controls in left-to-right order.</param>
    public static StackPanel Row(double gap, params Control[] children)
    {
        var p = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = gap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var c in children)
            p.Children.Add(c);
        return p;
    }

    /// <summary>Stacks controls vertically.</summary>
    /// <param name="gap">Space between controls.</param>
    /// <param name="children">Controls in top-to-bottom order.</param>
    public static StackPanel Col(double gap, params Control[] children)
    {
        var p = new StackPanel { Spacing = gap };
        foreach (var c in children)
            p.Children.Add(c);
        return p;
    }

    /// <summary>Places one control in each grid column.</summary>
    /// <param name="spec">Avalonia column widths. For example, "*,Auto" gives remaining space to the first control.</param>
    /// <param name="children">Controls in column order, starting on the left.</param>
    public static Grid Columns(string spec, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new(spec) };
        for (int i = 0; i < children.Length; i++)
        {
            Grid.SetColumn(children[i], i);
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    /// <summary>Wraps a control in a bordered panel.</summary>
    /// <param name="c">Control to place inside.</param>
    /// <param name="bg">Background brush. Defaults to Theme.Panel.</param>
    /// <param name="pad">Space inside the border.</param>
    /// <param name="radius">Corner radius. Use zero for square corners.</param>
    public static Border Card(
        Control c,
        IBrush? bg = null,
        double pad = UiMetrics.CardPadding,
        double radius = UiMetrics.CardRadius
    ) =>
        new()
        {
            Background = bg ?? Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(1),
            Padding = new(pad),
            CornerRadius = new(radius),
            Child = c,
        };

    /// <summary>Creates a thin divider.</summary>
    /// <param name="vertical">True for a vertical divider in a row. The default is horizontal.</param>
    public static Border Rule(bool vertical = false) =>
        new()
        {
            Background = Edge,
            Height = vertical ? 22 : 1,
            Width = vertical ? 1 : double.NaN,
            Margin = vertical ? new(5, 0) : new(0, 3),
        };

    /// <summary>Creates a square icon from shared or plugin artwork.</summary>
    /// <param name="name">Shared name such as home, or an icon returned by PluginBuilder.Icon.</param>
    /// <param name="color">Stroke brush. Defaults to Theme.Text.</param>
    /// <param name="size">Width and height in device-independent pixels.</param>
    public static Control Icon(UiIcon name, IBrush? color = null, int size = UiMetrics.IconSize) =>
        Icon(name, color, size, out _);

    static Control Icon(UiIcon name, IBrush? color, int size, out Path path)
    {
        path = new Path
        {
            Data = name.Geometry(),
            Stroke = color ?? Text,
            StrokeThickness = UiMetrics.IconStroke,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = UiMetrics.IconCanvas,
            Height = UiMetrics.IconCanvas,
        };
        return new Viewbox
        {
            Child = path,
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    internal static Button FavoriteButton(string label, bool favorite, IBrush accent, Action<bool> changed)
    {
        var button = Btn("", null, flat: true);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(7);
        button.Content = Icon("star", Muted, UiMetrics.IconSize, out var star);
        void Update()
        {
            star.Stroke = favorite ? accent : Muted;
            star.Fill = favorite ? accent : null;
            var tip = favorite ? $"Remove {label} from favorites" : $"Add {label} to favorites";
            ToolTip.SetTip(button, tip);
            AutomationProperties.SetName(button, tip);
        }
        Update();
        button.Click += (_, _) =>
        {
            favorite = !favorite;
            Update();
            changed(favorite);
        };
        return button;
    }

    /// <summary>Creates a button whose tooltip tracks the current shortcut.</summary>
    /// <param name="label">Button text. Use an empty string for an icon-only button.</param>
    /// <param name="action">Action to run on click.</param>
    /// <param name="icon">Shared icon name or handle from PluginBuilder.Icon.</param>
    /// <param name="shortcut">Binding to display. Register the action separately with PluginBuilder.Command.</param>
    /// <param name="accent">Use the mint background for a primary action.</param>
    /// <param name="flat">Hide the normal background unless accent is true.</param>
    public static Button Btn(
        string label,
        Action action,
        UiIcon icon,
        Shortcut shortcut,
        bool accent = false,
        bool flat = false
    )
    {
        var button = Btn(label, action, icon, accent: accent, flat: flat);
        button.Bind(
            ToolTip.TipProperty,
            new Avalonia.Data.Binding(nameof(Shortcut.Tip)) { Source = shortcut }
        );
        return button;
    }

    /// <summary>Creates a button with optional text, icon and tooltip.</summary>
    /// <param name="label">Button text. Use an empty string for an icon-only button.</param>
    /// <param name="action">Action to run on click, or null to attach your own handler.</param>
    /// <param name="icon">Shared icon name, plugin icon, or null for text only.</param>
    /// <param name="tip">Optional tooltip text.</param>
    /// <param name="accent">Use the mint background for a primary action.</param>
    /// <param name="flat">Hide the normal background unless accent is true.</param>
    public static Button Btn(
        string label,
        Action? action,
        UiIcon? icon = null,
        string? tip = null,
        bool accent = false,
        bool flat = false
    )
    {
        var ink = accent ? Deep : Text;
        var row = Row(7);
        if (icon != null)
            row.Children.Add(Icon(icon, ink));
        if (label != "")
            row.Children.Add(T(label, UiMetrics.BodyFont, ink, true));
        var b = new Button
        {
            Content = row,
            Padding = new(label == "" ? 8 : 12, 7),
            MinHeight = UiMetrics.ControlHeight,
            CornerRadius = new(7),
            Background =
                accent ? Mint
                : flat ? Brushes.Transparent
                : Raised,
            BorderThickness = new(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        if (tip != null)
            ToolTip.SetTip(b, tip);
        if (action != null)
            b.Click += (_, _) => action();
        return b;
    }

    /// <summary>Creates a single-line text input.</summary>
    /// <param name="hint">Placeholder shown when the field is empty.</param>
    /// <param name="value">Initial text. Defaults to empty.</param>
    public static TextBox Field(string hint, string value = "") =>
        new()
        {
            Watermark = hint,
            Text = value,
            FontSize = UiMetrics.BodyFont,
            Background = Base,
            BorderBrush = Edge,
            CornerRadius = new(6),
            Padding = new(9, 7),
            MinHeight = UiMetrics.ControlHeight,
            MinWidth = 0,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

    /// <summary>Creates a small uppercase section heading.</summary>
    /// <param name="s">Heading text.</param>
    public static TextBlock Section(string s)
    {
        var t = T(s.ToUpperInvariant(), UiMetrics.CaptionFont, Muted, true);
        t.LetterSpacing = 1.3;
        return t;
    }

    /// <summary>Creates secondary text that wraps across lines.</summary>
    /// <param name="s">Explanation or hint to show.</param>
    public static TextBlock Note(string s)
    {
        var t = T(s, UiMetrics.BodyFont, Muted);
        t.TextWrapping = TextWrapping.Wrap;
        t.LineHeight = 20;
        return t;
    }

    /// <summary>Builds a checkbox that applies its change when the user checks or clears it.</summary>
    /// <param name="title">Label beside the checkbox.</param>
    /// <param name="value">Initial checked state.</param>
    /// <param name="update">Applies the new checked state to the editor.</param>
    public static CheckBox Toggle(string title, bool value, Action<bool> update)
    {
        var c = new CheckBox
        {
            Content = title,
            IsChecked = value,
            FontSize = 12,
            Padding = new(4, 0),
            MinWidth = 0,
        };
        c.IsCheckedChanged += (_, _) => update(c.IsChecked == true);
        return c;
    }
}
