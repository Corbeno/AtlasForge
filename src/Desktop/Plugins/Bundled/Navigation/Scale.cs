using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace AtlasForge;

internal sealed class Scale(Editor editor) : OverlayText, IDisposable
{
    protected override Control Surface => editor.Surface;
    readonly Pen hover = new(Brushes.White, 2);

    const int MaxWidth = 105;
    int captionDistance;
    TextLayout? caption;

    public void Dispose()
    {
        caption?.Dispose();
        caption = null;
    }

    // Choose the largest 1, 2 or 5 multiple of a power of ten that fits the bar.
    internal static int Distance(double availableMeters)
    {
        double limit = Math.Min(availableMeters, 20_000_000);
        int unit = 1;
        while (unit * 10 <= limit)
            unit *= 10;
        if (unit * 5 <= limit)
            return unit * 5;
        return unit * 2 <= limit ? unit * 2 : unit;
    }

    TextLayout Caption(int meters)
    {
        if (caption != null && captionDistance == meters)
            return caption;
        var font = new Typeface(TextElement.GetFontFamily(Surface), FontStyle.Normal, FontWeight.Medium);
        var text = meters >= 1000 ? $"{meters / 1000} km" : $"{meters} m";
        var next = new TextLayout(text, font, 11.5, Ink("E1EBF2"));
        caption?.Dispose();
        captionDistance = meters;
        return caption = next;
    }

    public void Draw(DrawingContext dc, Camera cam)
    {
        double metersPerPixel = Mercator.Meters(cam.Center) / cam.Scale;
        int meters = Distance(MaxWidth * metersPerPixel);
        var a = new Point(22, Bounds.Height - 25);
        var b = a + new Point(meters / metersPerPixel, 0);
        dc.DrawRectangle(shadow, null, new Rect(a.X - 9, a.Y - 24, b.X - a.X + 18, 34), 6, 6);
        dc.DrawLine(hover, a, b);
        dc.DrawLine(hover, a, a - new Point(0, 5));
        dc.DrawLine(hover, b, b - new Point(0, 5));
        Caption(meters).Draw(dc, a - new Point(0, 20));
    }
}
