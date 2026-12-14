using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

// The overview and the editing grid share the same projected coordinate system.
public readonly record struct Raster(int Z, int X, int Y)
{
    public int Span => MapDefaults.TilePixels << MapDefaults.ReferenceZoom >> Z;
    public Rect Bounds => new(X * Span, Y * Span, Span, Span);
    public Raster Parent => new(Z - 1, X / 2, Y / 2);

    public static IEnumerable<Raster> Visible(Rect view, int z)
    {
        int count = 1 << z;
        int span = MapDefaults.TilePixels << MapDefaults.ReferenceZoom >> z;
        int x0 = Math.Max(0, (int)Math.Floor(view.Left / span));
        int x1 = Math.Min(count, (int)Math.Ceiling(view.Right / span));
        int y0 = Math.Max(0, (int)Math.Floor(view.Top / span));
        int y1 = Math.Min(count, (int)Math.Ceiling(view.Bottom / span));
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
            yield return new(z, x, y);
    }
}
