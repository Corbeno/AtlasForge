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
    readonly Pen selected = new(accent, 3);
    readonly Pen hover = new(Brushes.White, 2);
    readonly Pen guide = new(accent, 2, DashStyle.Dash);
    readonly Pen dot = new(outline, 1.5);
    readonly Pen rim = new(accent, 2);

    void DrawSelection(Editor host, DrawingContext dc)
    {
        var cam = editor.Camera;
        if (cam.Overview)
            return;
        void Mark(Point pt, bool active = false) =>
            dc.DrawEllipse(active ? accent : foreground, dot, pt, active ? 5 : 4, active ? 5 : 4);
        void Outline(Shape s, bool focused)
        {
            Point Pos(int i) =>
                cam.Screen(
                    Drag != null && s.Data.Nodes.Length > 0 && s.Data.Nodes[i] == Drag.Key.Id
                        ? DragAt
                        : s.Points[i]
                );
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
                g.BeginFigure(Pos(0), s.Data.Area);
                for (int i = 1; i < s.Points.Length; i++)
                    g.LineTo(Pos(i));
                g.EndFigure(s.Data.Closed);
            }
            dc.DrawGeometry(focused && s.Data.Area ? wash : null, focused ? selected : hover, path);
            if (focused)
                for (int i = 0; i < s.Points.Length; i++)
                    Mark(Pos(i));
        }
        var doc = editor.Doc;
        if (editor.Hover != null && !editor.Selection.Contains(editor.Hover.Data.Key))
            Outline(editor.Hover, false);
        if (Drag != null)
            foreach (var key in doc.Users(Drag.Key))
                if (doc.Index.Shapes.TryGetValue(key, out var way))
                    Outline(way, true);
        foreach (var k in editor.Selection)
            if (doc.Index.Shapes.TryGetValue(k, out var sel))
                Outline(sel, true);
    }

    void DrawDraft(Editor host, DrawingContext dc)
    {
        var cam = editor.Camera;
        if (cam.Overview)
            return;
        if (Draft.Count > 0)
        {
            var points = Draft.Select(n => cam.Screen(n.Position)).ToArray();
            for (int i = 1; i < points.Length; i++)
                dc.DrawLine(selected, points[i - 1], points[i]);
            foreach (var p in points)
                dc.DrawEllipse(accent, dot, p, 5, 5);
            var end = editor.Hover == null ? editor.Mouse : cam.Screen(editor.Hover.Points[0]);
            dc.DrawLine(guide, points[^1], end);
            if (editor.ActiveTool == Drawing.Area)
                dc.DrawLine(guide, end, points[0]);
        }
    }
}
