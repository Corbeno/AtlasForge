using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AtlasForge.Rendering;

/// <summary>Reusable text cache for map decorations.</summary>
public abstract class OverlayText
{
    /// <summary>Control used for font and layout.</summary>
    protected abstract Control Surface { get; }

    /// <summary>Current drawing area.</summary>
    protected Rect Bounds => Surface.Bounds;

    /// <summary>Convert RGB or ARGB digits to a brush.</summary>
    protected static IBrush Ink(string hex) => new SolidColorBrush(Color.Parse("#" + hex));

    readonly Dictionary<string, FormattedText> cache = new();

    /// <summary>Backdrop for readable text.</summary>
    protected readonly IBrush shadow = Ink(MapColors.LabelShadow);
    readonly IBrush labelColor = Ink(MapColors.Label);

    /// <summary>Get a cached map label in the surface font.</summary>
    protected FormattedText TextFor(string s)
    {
        if (cache.TryGetValue(s, out var found))
            return found;
        if (cache.Count > RenderMetrics.LabelCacheLimit)
            cache.Clear();
        return cache[s] = new FormattedText(
            s,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(TextElement.GetFontFamily(Surface), FontStyle.Normal, FontWeight.Medium),
            11.5,
            labelColor
        );
    }
}
