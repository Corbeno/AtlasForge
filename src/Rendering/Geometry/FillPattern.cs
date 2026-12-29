using Avalonia.Media;

namespace AtlasForge.Rendering;

/// <summary>A repeating, transparent tile drawn over an area fill. Create once and share across styles.</summary>
public sealed class FillPattern
{
    readonly byte[] pixels;

    /// <summary>Tile width in logical pixels.</summary>
    public int Width { get; }

    /// <summary>Tile height in logical pixels.</summary>
    public int Height { get; }

    /// <summary>Optional base tint over background imagery, including its opacity.</summary>
    public Color? ImageryFill { get; }

    /// <summary>Premultiplied RGBA bytes, top row first, at two samples per logical pixel on each axis.</summary>
    public ReadOnlySpan<byte> Pixels => pixels;

    /// <summary>Sample the tile once at construction. The callback is not retained.</summary>
    /// <param name="width">Horizontal repeat distance in logical pixels.</param>
    /// <param name="height">Vertical repeat distance in logical pixels.</param>
    /// <param name="sample">Color at logical coordinates from the top left. Transparent pixels reveal the base fill.</param>
    /// <param name="imageryFill">Override the base tint when imagery is active. Null keeps the normal fill.</param>
    public FillPattern(int width, int height, Func<double, double, Color> sample, Color? imageryFill = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(sample);
        Width = width;
        Height = height;
        ImageryFill = imageryFill;
        pixels = new byte[checked(width * height * 16)];
        var offset = 0;
        for (int y = 0; y < height * 2; y++)
        for (int x = 0; x < width * 2; x++)
        {
            var c = sample((x + 0.5) / 2, (y + 0.5) / 2);
            pixels[offset++] = (byte)((c.R * c.A + 127) / 255);
            pixels[offset++] = (byte)((c.G * c.A + 127) / 255);
            pixels[offset++] = (byte)((c.B * c.A + 127) / 255);
            pixels[offset++] = c.A;
        }
    }
}
