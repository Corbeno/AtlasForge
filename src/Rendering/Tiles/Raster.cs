using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

// The overview and the editing grid share the same projected coordinate system.
/// <summary>A map image tile at a specific zoom level.</summary>
/// <param name="Z">Integer tile zoom.</param>
/// <param name="X">Column from the west edge.</param>
/// <param name="Y">Row from the north edge.</param>
public readonly record struct Raster(int Z, int X, int Y)
{
    /// <summary>Tile width and height in projected world units.</summary>
    public int Span => MapDefaults.TilePixels << MapDefaults.ReferenceZoom >> Z;

    /// <summary>Area covered by the image in world coordinates.</summary>
    public Rect Bounds => new(X * Span, Y * Span, Span, Span);

    /// <summary>Tile one zoom level farther out that contains this one. Use only above zoom zero.</summary>
    public Raster Parent => new(Z - 1, X / 2, Y / 2);

    /// <summary>Enumerate image tiles touching the given world rectangle at zoom z.</summary>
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
