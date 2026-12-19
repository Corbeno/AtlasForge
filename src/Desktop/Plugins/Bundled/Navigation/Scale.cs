using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AtlasForge;

internal sealed class Scale(Editor editor) : OverlayText
{
    protected override Control Surface => editor.Surface;
    readonly Pen hover = new(Brushes.White, 2);

    public void Draw(DrawingContext dc, Camera cam)
    {
        double unit = Mercator.Meters(cam.Center) / cam.Scale;
        var scale = new[]
        {
            1,
            2,
            5,
            10,
            20,
            50,
            100,
            200,
            500,
            1000,
            2000,
            5000,
            10000,
            20000,
            50000,
            100000,
            200000,
            500000,
            1000000,
            2000000,
            5000000,
            10000000,
            20000000,
        }.LastOrDefault(x => x <= unit * 105, 1);
        var a = new Point(22, Bounds.Height - 25);
        var b = a + new Point(scale / unit, 0);
        dc.DrawRectangle(shadow, null, new Rect(a.X - 9, a.Y - 24, b.X - a.X + 18, 34), 6, 6);
        dc.DrawLine(hover, a, b);
        dc.DrawLine(hover, a, a - new Point(0, 5));
        dc.DrawLine(hover, b, b - new Point(0, 5));
        dc.DrawText(TextFor(scale >= 1000 ? $"{scale / 1000} km" : $"{scale} m"), a - new Point(0, 20));
    }
}
