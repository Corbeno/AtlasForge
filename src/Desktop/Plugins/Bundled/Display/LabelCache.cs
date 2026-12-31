using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace AtlasForge;

// Keep placement and its measurements together. Only Prepare runs on mesh workers.
internal sealed class LabelCache(Control surface, IBrush ink) : IDisposable
{
    LabelLayout labels = new();
    readonly Dictionary<string, TextLayout> layouts = [];

    // Keep cheap measurements for the last placement, including rejected names.
    // A dense view can have far more candidates than the glyph cache can hold.
    Dictionary<string, Size> sizes = [];
    Dictionary<string, Size> nextSizes = [];
    readonly Queue<string> insertionOrder = [];

    const double FontSize = 11.5;
    Typeface Font => new(TextElement.GetFontFamily(surface), FontStyle.Normal, FontWeight.Medium);

    // Only the initial view needs a cold start. Publish a snapshot, never a control
    // or any part of the mutable camera, to the mesh workers.
    sealed record InitialView(Rect Bounds, double Zoom, Typeface Font, CancellationToken Lifetime)
    {
        public readonly ConcurrentDictionary<string, Size> Sizes = new();
    }

    InitialView? initial;

    internal void Prepare(Mesh mesh)
    {
        var view = Volatile.Read(ref initial);
        if (view == null || mesh.Labels.Length == 0 || !mesh.Bounds.Intersects(view.Bounds))
            return;
        try
        {
            MeasureInitialView(mesh, view);
        }
        catch (InvalidOperationException ex)
        {
            // Fall back once per document if the backend requires UI-thread shaping.
            if (ReferenceEquals(Interlocked.CompareExchange(ref initial, null, view), view))
                PluginHost.Log($"Deferred label measurement to the UI thread · {ex.Message}");
        }
    }

    void MeasureInitialView(Mesh mesh, InitialView view)
    {
        foreach (var label in mesh.Labels)
        {
            if (view.Lifetime.IsCancellationRequested || !ReferenceEquals(view, Volatile.Read(ref initial)))
                return;
            if (
                label.Text.Length > RenderMetrics.LabelMaxChars
                || !view.Bounds.Contains(label.Position)
                || view.Zoom < RenderMetrics.LabelZoom + label.Priority * RenderMetrics.LabelPriorityStep
            )
                continue;
            view.Sizes.GetOrAdd(
                label.Text,
                static (name, font) =>
                {
                    using var text = new TextLayout(name, font, FontSize, null);
                    return new Size(text.Width, text.Height);
                },
                view.Font
            );
        }
    }

    public void Dispose() => ClearLayouts();

    internal void Reset(Camera camera, bool names, CancellationToken lifetime)
    {
        ClearLayouts();
        // Retained feature IDs and accepted placements belong to the previous document.
        labels = new();
        if (names && camera.Zoom >= RenderMetrics.LabelZoom)
        {
            var padding = (RenderMetrics.LabelGuard + RenderMetrics.LabelCoverage) / camera.Scale;
            Volatile.Write(
                ref initial,
                new InitialView(camera.View.Inflate(padding), camera.Zoom, Font, lifetime)
            );
        }
    }

    void ClearLayouts()
    {
        Volatile.Write(ref initial, null);
        foreach (var layout in layouts.Values)
            layout.Dispose();
        layouts.Clear();
        insertionOrder.Clear();
        sizes.Clear();
        nextSizes.Clear();
    }

    // Reuse shaped glyphs as well as measurements. FormattedText formats again on DrawText.
    TextLayout Shape(string name) => new(name, Font, FontSize, ink);

    internal TextLayout Layout(string name)
    {
        if (layouts.TryGetValue(name, out var text))
            return text;
        if (layouts.Count >= RenderMetrics.LabelCacheLimit)
        {
            layouts.Remove(insertionOrder.Dequeue(), out var oldest);
            oldest!.Dispose();
        }
        text = Shape(name);
        insertionOrder.Enqueue(name);
        return layouts[name] = text;
    }

    Size Measure(string name)
    {
        if (nextSizes.TryGetValue(name, out var size))
            return size;
        if (
            sizes.TryGetValue(name, out size)
            || Volatile.Read(ref initial)?.Sizes.TryGetValue(name, out size) == true
        )
            return nextSizes[name] = size;
        if (layouts.TryGetValue(name, out var text))
            return nextSizes[name] = new(text.Width, text.Height);
        using var measured = Shape(name);
        return nextSizes[name] = new(measured.Width, measured.Height);
    }

    internal Size SizeOf(string name) => sizes[name];

    internal List<Label> Place(Camera camera, MapRenderer map)
    {
        int updates = labels.Updates;
        labels.Update(camera, map.Revision, map.Scene.Values, Measure);
        if (labels.Updates != updates)
        {
            if (map.Scene.Count != 0)
                Volatile.Write(ref initial, null);
            (sizes, nextSizes) = (nextSizes, sizes);
            nextSizes.Clear();
        }
        return labels.Accepted;
    }
}
