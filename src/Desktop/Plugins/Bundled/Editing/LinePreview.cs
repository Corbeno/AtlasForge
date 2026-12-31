using Avalonia;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    (Cell Cell, Mesh Mesh)? linePreview;
    Point previewEnd;
    int previewCount;
    float extensionLength;

    void RequestLinePreview()
    {
        if (editor.ActiveTool != Drawing.Way)
            return;
        if (Draft.Count == 0)
            ClearLinePreview();
        else
            editor.Map.RequestNextFrameRendering();
    }

    void ClearLinePreview()
    {
        if (linePreview != null)
            editor.Map.RequestNextFrameRendering();
        linePreview = null;
        previewCount = 0;
        extensionLength = 0;
    }

    (Cell Cell, Mesh Mesh)? LinePreview()
    {
        if (Draft.Count == 0)
            return null;
        var end = DraftPosition(previewSnap);
        if (previewCount == Draft.Count && previewEnd == end)
            return linePreview;
        previewCount = Draft.Count;
        previewEnd = end;
        Shape? original = null;
        if (extension != null && !editor.Doc.Index.Shapes.TryGetValue(extension.Key, out original))
        {
            // Partial downloads can have an endpoint without an indexed parent shape.
            original = new Shape(
                extension,
                [Draft[0].Position, end],
                new Rect(Draft[0].Position, end).Normalize()
            );
        }
        return linePreview = BuildLinePreview(
            Draft,
            end,
            original,
            extension != null && prepend,
            extensionLength,
            mapStyle ??= editor.StyleResolver()
        );
    }

    internal static float PathLength(IReadOnlyList<Point> points)
    {
        float distance = 0;
        for (int i = 1; i < points.Count; i++)
            distance += (float)(points[i] - points[i - 1]).ToVector().Length;
        return distance;
    }

    internal static (Cell Cell, Mesh Mesh)? BuildLinePreview(
        IReadOnlyList<Feature> draft,
        Point end,
        Shape? original,
        bool prepend,
        float extensionLength,
        Func<Shape, FeatureStyle> resolve
    )
    {
        bool cursor = draft[^1].Position != end;
        int count = draft.Count + (cursor ? 1 : 0);
        if (count < 2)
            return null;
        var points = new Point[count];
        var ids = new long[count];
        for (int i = 0; i < count; i++)
        {
            int index = prepend ? count - 1 - i : i;
            points[index] = i < draft.Count ? draft[i].Position : end;
            ids[index] = i < draft.Count ? draft[i].Key.Id : 0;
        }
        var cell = Cell.At(points[0]);
        var way = new Feature(new(Kind.Way, 0), 0, default, ids);
        var shape = new Shape(way, [.. points], Shape.Extent(points)) { IsArea = false };
        var style = resolve(original ?? shape);
        var mesh = Mesh.Build(cell, [shape], _ => style with { Label = null });
        // The saved portion stays in its existing cell. Match its dash phase at the joint.
        if (original != null && style.Stroke.Dash > 0)
        {
            var offset = prepend ? -PathLength(points) : extensionLength;
            for (int i = 0; i < mesh.Lines.Length; i++)
            {
                ref var stroke = ref mesh.Lines[i];
                if (stroke.Dash > 0)
                    stroke = stroke with { Distance = stroke.Distance + offset };
            }
        }
        return (cell, mesh);
    }
}
