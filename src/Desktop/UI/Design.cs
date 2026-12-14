using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using Palette = AtlasForge.Theme;
using Path = Avalonia.Controls.Shapes.Path;

namespace AtlasForge;

static class Ui
{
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

    public static StackPanel Col(double gap, params Control[] children)
    {
        var p = new StackPanel { Spacing = gap };
        foreach (var c in children)
            p.Children.Add(c);
        return p;
    }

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

    public static Border Rule(bool vertical = false) =>
        new()
        {
            Background = Edge,
            Height = vertical ? 22 : 1,
            Width = vertical ? 1 : double.NaN,
            Margin = vertical ? new(5, 0) : new(0, 3),
        };

    public static Control Icon(string name, IBrush? color = null, int size = UiMetrics.IconSize)
    {
        var path = new Path
        {
            Data = IconAssets.Geometry(name),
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

    public static Button Btn(
        string label,
        Action action,
        string icon,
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

    public static Button Btn(
        string label,
        Action? action,
        string? icon = null,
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

    public static TextBlock Section(string s)
    {
        var t = T(s.ToUpperInvariant(), UiMetrics.CaptionFont, Muted, true);
        t.LetterSpacing = 1.3;
        return t;
    }

    public static TextBlock Note(string s)
    {
        var t = T(s, UiMetrics.BodyFont, Muted);
        t.TextWrapping = TextWrapping.Wrap;
        t.LineHeight = 20;
        return t;
    }
}
