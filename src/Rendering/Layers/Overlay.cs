using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AtlasForge.Rendering;

/// <summary>Pointer surface and ordered plugin drawing callbacks above the GPU map.</summary>
public sealed class Overlay : Control
{
    /// <summary>Draw registered layers in logical pixels.</summary>
    public Action<DrawingContext>? Draw { get; set; }

    /// <inheritdoc/>
    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        Draw?.Invoke(dc);
    }
}
