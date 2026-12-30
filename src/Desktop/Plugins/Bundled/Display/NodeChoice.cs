using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using static AtlasForge.Ui;
using Geometry = Avalonia.Media.Geometry;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

internal sealed class NodeChoice : RadioButton
{
    public NodeMode Mode { get; }

    public NodeChoice(NodeMode mode, string title, string description)
    {
        Mode = mode;
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this, title);
        AutomationProperties.SetHelpText(this, description);
        var ring = new Ellipse
        {
            Width = 16,
            Height = 16,
            StrokeThickness = 1.5,
        };
        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = Palette.Mint,
        };
        var indicator = new Grid { Children = { ring, dot } };
        var caption = Col(2, Row(8, indicator, T(title, bold: true)), Note(description));
        caption.Margin = new(12, 8, 12, 9);
        var frame = new Border
        {
            Child = Col(0, new NodePreview(mode), caption),
            CornerRadius = new(7),
            BorderThickness = new(2),
            ClipToBounds = true,
        };
        Template = new FuncControlTemplate<NodeChoice>((_, _) => frame);
        void Refresh()
        {
            bool selected = IsChecked == true;
            dot.IsVisible = selected;
            ring.Stroke = selected ? Palette.Mint : Palette.Muted;
            frame.Background =
                selected ? Palette.Deep
                : IsPointerOver ? Palette.Edge
                : Palette.Raised;
            frame.BorderBrush =
                IsKeyboardFocusWithin ? Palette.Text
                : selected ? Palette.Mint
                : IsPointerOver ? Palette.Muted
                : Palette.Edge;
        }
        PropertyChanged += (_, change) =>
        {
            if (
                change.Property == IsCheckedProperty
                || change.Property == IsPointerOverProperty
                || change.Property == IsKeyboardFocusWithinProperty
            )
                Refresh();
        };
        Refresh();
    }
}

// All four choices use the same miniature intersection and building footprints.
internal sealed class NodePreview : Control
{
    static readonly Point[] street =
    [
        new(-200, 61),
        new(-72, 51),
        new(-43, 49),
        new(-16, 47),
        new(0, 43),
        new(15, 37),
        new(29, 29),
        new(43, 24),
        new(69, 20),
        new(200, 8),
    ];
    static readonly Point[] crossing = [new(-21, -5), new(-11, 18), new(0, 43), new(11, 68), new(18, 84)];
    static readonly Pen casing = new(Palette.Base, 9, lineCap: PenLineCap.Round);
    static readonly Pen road = new(new SolidColorBrush(Color.Parse("#E8B577")), 5, lineCap: PenLineCap.Round);
    static readonly Pen side = new(Palette.Muted, 4, lineCap: PenLineCap.Round);
    static readonly Pen hovered = new(Palette.Mint, 4, lineCap: PenLineCap.Round);
    static readonly Pen outline = new(Palette.Base, 1.6);
    static readonly Pen wall = new(new SolidColorBrush(Color.Parse("#667B90")));
    static readonly Geometry pointer = Geometry.Parse(
        "M 8 37 L 10 56 L 15 51 L 20 60 L 24 58 L 19 49 L 26 48 Z"
    );
    readonly NodeMode mode;

    public NodePreview(NodeMode mode)
    {
        this.mode = mode;
        Height = 76;
        ClipToBounds = true;
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Palette.Base, new Rect(Bounds.Size));
        using var center = dc.PushTransform(Matrix.CreateTranslation(Bounds.Width / 2, 0));
        void Building(double x, double y, double w, double h) =>
            dc.DrawRectangle(Palette.Raised, wall, new Rect(x, y, w, h), 2, 2);
        Building(-131, 9, 32, 28);
        Building(-89, 14, 21, 22);
        Building(-61, 7, 25, 29);
        Building(-69, 64, 40, 21);
        Building(34, 53, 22, 27);
        Building(65, 38, 31, 20);
        Building(107, 34, 30, 29);
        void Line(Point[] path, Pen pen)
        {
            for (int i = 1; i < path.Length; i++)
                dc.DrawLine(pen, path[i - 1], path[i]);
        }
        Line(crossing, casing);
        Line(street, casing);
        Line(crossing, side);
        Line(street, road);
        void Dot(Point point, double radius) => dc.DrawEllipse(Palette.Text, outline, point, radius, radius);
        if (mode == NodeMode.Adaptive)
        {
            using var opacity = dc.PushOpacity(0.75);
            Dot(street[1], 2.6);
            Dot(street[4], 3.5);
            Dot(street[8], 2.6);
        }
        else if (mode == NodeMode.Always)
        {
            foreach (var point in street)
                Dot(point, 4);
            Dot(crossing[1], 4);
            Dot(crossing[3], 4);
        }
        else if (mode == NodeMode.OnHover)
        {
            Line(crossing, hovered);
            foreach (var point in crossing)
                Dot(point, 4);
            dc.DrawGeometry(Palette.Text, outline, pointer);
        }
    }
}
