using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    static IBrush accent => Theme.Mint;
    static IBrush foreground => Theme.Text;
    static IBrush outline => Theme.Deep;

    static IBrush Ink(string hex) => new SolidColorBrush(Color.Parse("#" + hex));

    readonly IBrush wash = Ink("3060E2BF");
    readonly Pen selectedFill = new(Ink("3060E2BF"), lineJoin: PenLineJoin.Round);
    readonly Pen hoverFill = new(Ink("28FFFFFF"), lineJoin: PenLineJoin.Round);
    readonly Pen selected = new(accent, 3);
    readonly Pen hover = new(Brushes.White, 2);
    readonly Pen guide = new(accent, 2, DashStyle.Dash);
    readonly Pen dot = new(outline, 1.5);
    readonly Pen rim = new(accent, 2);

    readonly SelectionView selectionView = new();

    void DrawSelection(Editor host, DrawingContext dc)
    {
        var cam = editor.Camera;
        if (cam.Overview)
            return;
        // The geometry clip keeps only the inner half of the stroke.
        selectedFill.Thickness = hoverFill.Thickness = 2 * RenderMetrics.AreaInset(cam.Zoom);
        void Mark(Point pt, bool active = false) =>
            dc.DrawEllipse(active ? accent : foreground, dot, pt, active ? 5 : 4, active ? 5 : 4);
        Point Pos(Shape s, int i) =>
            cam.Screen(
                Drag != null && s.Data.Nodes.Length > 0 && s.Data.Nodes[i] == Drag.Key.Id
                    ? DragAt
                    : s.Points[i]
            );
        void Outline(Shape s, bool focused, bool showBand = true)
        {
            if (s.Points.Length == 1)
            {
                var p = cam.Screen(Drag == s.Data ? DragAt : s.Points[0]);
                dc.DrawEllipse(wash, focused ? rim : hover, p, 10, 10);
                Mark(p, focused);
                return;
            }
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                g.BeginFigure(Pos(s, 0), showBand && s.IsArea);
                for (int i = 1; i < s.Points.Length; i++)
                    g.LineTo(Pos(s, i));
                g.EndFigure(s.Data.Closed);
            }
            if (showBand && s.IsArea)
            {
                using var clip = dc.PushGeometryClip(path);
                dc.DrawGeometry(null, focused ? selectedFill : hoverFill, path);
            }
            dc.DrawGeometry(null, focused ? selected : hover, path);
        }
        var doc = editor.Doc;
        void Handles(Shape way)
        {
            int count = way.Points.Length - (way.Data.Closed ? 1 : 0);
            for (int i = 0; i < count; i++)
                if (editor.Hover?.Data.Key != Key.N(way.Data.Nodes[i]) && Drag?.Key.Id != way.Data.Nodes[i])
                    Mark(cam.Screen(way.Points[i]));
        }
        if (editor.Hover != null && !editor.Selection.Contains(editor.Hover.Data.Key))
            foreach (var item in Osm.Parts(doc, [editor.Hover.Data.Key]))
                if (doc.Index.Shapes.TryGetValue(item.Key, out var hovered))
                    Outline(hovered, false, editor.Hover.Data.Key.Type != Kind.Relation);
        if (Drag != null)
            foreach (var key in doc.Users(Drag.Key))
                if (doc.Index.Shapes.TryGetValue(key, out var way))
                    Outline(way, true);
        // Derive the size directly so rounding in world coordinates cannot invalidate a pan.
        var view = new Rect(cam.World(default), cam.Size / cam.Scale);
        var parts = selectionView.Update(doc, editor.Selection, view.Inflate(12 / cam.Scale));
        void DrawBulk(DrawingContext target)
        {
            // One outline per way still shows its footprint. Reserve full editing detail
            // for the object under the pointer while hundreds of objects are visible.
            var lines = new StreamGeometry();
            var dots = new HashSet<(int, int)>();
            var scale = cam.Scale;
            using (var g = lines.Open())
            {
                foreach (var shape in parts)
                {
                    // A footprint smaller than the outline width reads as a point. Avoid
                    // drawing thousands of overlapping dots at the same screen location.
                    if (
                        shape.Data.Key.Type == Kind.Node
                        || (Drag == null && shape.Box.Width * scale < 3 && shape.Box.Height * scale < 3)
                    )
                    {
                        var p = cam.Screen(Drag == shape.Data ? DragAt : shape.Box.Center);
                        if (dots.Add(((int)(p.X / 3), (int)(p.Y / 3))))
                        {
                            if (shape.Data.Key.Type == Kind.Node)
                                target.DrawEllipse(accent, dot, p, 5, 5);
                            else
                                target.FillRectangle(
                                    accent,
                                    new Rect(Math.Round(p.X) - 2, Math.Round(p.Y) - 2, 4, 4)
                                );
                        }
                        continue;
                    }
                    g.BeginFigure(Pos(shape, 0), false);
                    for (int i = 1; i < shape.Points.Length; i++)
                        g.LineTo(Pos(shape, i));
                    g.EndFigure(shape.Data.Closed);
                }
            }
            target.DrawGeometry(null, selected, lines);
        }
        if (parts.Count > 200)
        {
            selectionView.Draw(dc, cam, editor.RenderScaling, Drag != null, DrawBulk);
            if (editor.Hover is { } hit && editor.Selection.Contains(hit.Data.Key))
            {
                Outline(hit, true);
                if (hit.Data.Key.Type == Kind.Way)
                    Handles(hit);
            }
        }
        else
        {
            foreach (var shape in parts)
                Outline(shape, true, editor.Selection.Contains(shape.Data.Key));
            foreach (var shape in parts)
                if (shape.Data.Key.Type == Kind.Way)
                    Handles(shape);
        }
        if (memberPreview is { } previewKey)
            foreach (var item in Osm.Parts(doc, [previewKey]))
                if (doc.Index.Shapes.TryGetValue(item.Key, out var highlighted))
                    Outline(highlighted, false, previewKey.Type != Kind.Relation);

        if (
            editor.ActiveTool != Drawing.Select
            || Drag != null
            || editor.Hover is not { } target
            || editor.GetService<IVertexDisplay>()?.Nodes == false
        )
            return;
        if (target.Data.Key.Type == Kind.Way)
        {
            if (!editor.Selection.Contains(target.Data.Key))
                Handles(target);
        }
        else
            foreach (var parent in doc.Users(target.Data.Key))
                if (
                    parent.Type == Kind.Way
                    && !editor.Selection.Contains(parent)
                    && doc.Index.Shapes.TryGetValue(parent, out var way)
                )
                    Handles(way);
    }

    void DrawDraft(Editor host, DrawingContext dc)
    {
        var cam = editor.Camera;
        if (cam.Overview)
            return;
        if (previewSnap is { } hit && (Drag != null || DraftPosition(hit) == hit.Position))
        {
            var center = cam.Screen(hit.Position);
            dc.DrawEllipse(null, hover, center, 8, 8);
            dc.DrawEllipse(accent, dot, center, 4, 4);
        }
        if (Draft.Count > 0)
        {
            var points = Draft.Select(n => cam.Screen(n.Position)).ToArray();
            for (int i = 1; i < points.Length; i++)
                dc.DrawLine(selected, points[i - 1], points[i]);
            foreach (var p in points)
                dc.DrawEllipse(accent, dot, p, 5, 5);
            var end = cam.Screen(DraftPosition(previewSnap));
            dc.DrawLine(guide, points[^1], end);
            if (DrawingArea)
            {
                if (AreaDrawing is { } policy && Draft.Count >= 2)
                {
                    var projected = new Feature(default, 0, cam.World(end), []);
                    if (policy.ClosingCorner([.. Draft, projected]) is { } extra)
                    {
                        dc.DrawLine(guide, end, cam.Screen(extra));
                        end = cam.Screen(extra);
                    }
                }
                dc.DrawLine(guide, end, points[0]);
            }
        }
    }
}
