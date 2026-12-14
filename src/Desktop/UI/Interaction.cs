using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using static AtlasForge.Theme;
using B = AtlasForge.Keybinds;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    public Tool Mode;
    public Key? Selected;
    public Shape? Hover;
    public Feature? Drag;
    public Point DragAt;
    public Point Mouse;
    public readonly List<Feature> Draft = new();
    Point down;
    Point downCenter;
    bool panning;
    bool moved;
    bool leftPan;
    bool Unsaved => Doc.Dirty || Draft.Count != 0 || tagDirty;

    void SetMode(Tool mode)
    {
        if (!ApplyTags())
            return;
        Mode = mode;
        Draft.Clear();
        Drag = null;
        Hover = null;
        Selected = null;
        for (int i = 0; i < modes.Length; i++)
        {
            bool active = i == (int)mode;
            modes[i].Background = active ? ActiveTool : Brushes.Transparent;
            var r = (StackPanel)modes[i].Content!;
            ((TextBlock)r.Children[1]).Foreground = active ? Mint : Palette.Text;
        }
        overlay.Cursor = new(mode == Tool.Select ? StandardCursorType.Arrow : StandardCursorType.Cross);
        RefreshHint();
        Select(null);
        overlay.Focus();
        Status(loader.Live ? "Live data enabled" : "Downloads paused");
    }

    void RefreshHint()
    {
        hintBox.IsVisible = !Cam.Overview && Mode != Tool.Select;
        finish.IsVisible = Mode is Tool.Way or Tool.Area;
        finish.IsEnabled = Draft.Count >= (Mode == Tool.Area ? 3 : 2);
        hint.Text =
            Mode == Tool.Point ? "Click to add a node"
            : Draft.Count == 0 ? "Click to start drawing"
            : $"{Draft.Count} nodes   ·   {B.RemoveLast.Keys} removes last";
        overlay.InvalidateVisual();
    }

    void Select(Key? k)
    {
        if (k != Selected)
            inspectorScroll.Offset = default;
        Selected = k;
        Inspect();
        Counts();
        overlay.InvalidateVisual();
    }

    void Commit(IEnumerable<Feature> items, Key? focus, Feature? delete = null)
    {
        Doc.Commit(items, delete);
        Hover = null;
        Map.Rebuild(Doc.Index);
        Select(focus);
    }

    void History(bool forward)
    {
        if (!ApplyTags())
            return;
        if (Draft.Count > 0)
        {
            Draft.RemoveAt(Draft.Count - 1);
            RefreshHint();
            return;
        }
        Doc.History(forward);
        Hover = null;
        Map.Rebuild(Doc.Index);
        Select(null);
    }

    void Remove()
    {
        if (Selected is not { } key || Doc.Find(key) is not { } f)
            return;
        if (Doc.Users(key).Any())
        {
            Status("Referenced by a way or relation · cannot delete");
            return;
        }
        Commit([], null, f);
    }

    void Press(object? sender, PointerPressedEventArgs e)
    {
        if (busy)
            return;
        var pt = e.GetCurrentPoint(overlay);
        Mouse = down = pt.Position;
        downCenter = Cam.Center;
        moved = false;
        overlay.Focus();
        e.Handled = true;
        if (Cam.Overview)
        {
            if (pt.Properties.IsLeftButtonPressed && e.ClickCount >= 2)
            {
                Cam.Center = Mercator.Clamp(Cam.World(Mouse));
                Cam.Zoom = e.KeyModifiers.HasFlag(B.JumpToEdit)
                    ? MapDefaults.DetailZoom
                    : Math.Min(MapDefaults.DetailZoom, Cam.Zoom + 2);
                View();
                return;
            }
            panning = true;
            leftPan = false;
            e.Pointer.Capture(overlay);
            return;
        }
        if (imagery.Active && pt.Properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(B.Align))
        {
            dragOffset = offset;
            e.Pointer.Capture(overlay);
            return;
        }
        if (pt.Properties.IsRightButtonPressed || pt.Properties.IsMiddleButtonPressed)
        {
            panning = true;
            leftPan = false;
            e.Pointer.Capture(overlay);
            return;
        }
        if (!pt.Properties.IsLeftButtonPressed || !ApplyTags())
            return;
        if (Mode != Tool.Select)
        {
            if (Mode == Tool.Point)
            {
                var node = Doc.Node(Cam.World(Mouse));
                SetMode(Tool.Select);
                Commit([node], node.Key);
                return;
            }
            if (e.ClickCount >= 2 && Draft.Count > 0)
            {
                Finish();
                return;
            }
            if (Draft.Count >= 3 && (Mouse - Cam.Screen(Draft[0].Position)).ToVector().Length < 10)
            {
                Finish(true);
                return;
            }
            var hit = SnapAt(Mouse, e.KeyModifiers);
            var n = hit?.Data ?? Doc.Node(Cam.World(Mouse));
            if (Draft.LastOrDefault()?.Key != n.Key)
                Draft.Add(n);
            RefreshHint();
            return;
        }
        var shape = Doc.Index.Pick(
            Cam.World(Mouse),
            UiMetrics.PickRadius / Cam.Scale,
            waysOnly: e.KeyModifiers.HasFlag(B.PickWay)
        );
        if (shape?.Data.Key.Type == Kind.Node)
        {
            Drag = shape.Data;
            DragAt = Drag.Position;
            Select(Drag.Key);
        }
        else
        {
            if (shape != null && e.ClickCount == 2)
            {
                Insert(shape, Cam.World(Mouse));
                return;
            }
            panning = true;
            leftPan = true;
        }
        e.Pointer.Capture(overlay);
    }

    Shape? SnapAt(Point p, KeyModifiers mods) =>
        !snap || mods.HasFlag(B.BypassSnap)
            ? null
            : Doc.Index.Pick(Cam.World(p), UiMetrics.SnapRadius / Cam.Scale, nodesOnly: true);

    void Move(object? sender, PointerEventArgs e)
    {
        Mouse = e.GetPosition(overlay);
        coords.Text = Mercator.Format(Mercator.Clamp(Cam.World(Mouse)));
        var delta = Mouse - down;
        if (dragOffset is { } start)
        {
            SetOffset(start.Drag(delta, Cam));
            return;
        }
        if (delta.ToVector().Length > UiMetrics.DragThreshold)
            moved = true;
        if (panning)
        {
            if (moved)
            {
                Cam.Center = Mercator.Clamp(downCenter - delta / Cam.Scale);
                Hover = null;
                View();
            }
            return;
        }
        if (Cam.Overview)
            return;
        if (Drag != null)
        {
            if (moved)
                DragAt = Mercator.Clamp(Drag.Position + delta / Cam.Scale);
            overlay.InvalidateVisual();
            return;
        }
        var previous = Hover;
        Hover =
            Mode == Tool.Select
                ? Doc.Index.Pick(
                    Cam.World(Mouse),
                    UiMetrics.PickRadius / Cam.Scale,
                    waysOnly: e.KeyModifiers.HasFlag(B.PickWay)
                )
            : Mode == Tool.Point ? null
            : SnapAt(Mouse, e.KeyModifiers);
        if (Hover != previous || Draft.Count > 0)
            overlay.InvalidateVisual();
    }

    void Release(object? sender, PointerReleasedEventArgs e)
    {
        if (dragOffset.HasValue)
        {
            dragOffset = null;
            e.Pointer.Capture(null);
            return;
        }
        if (Drag is { } n)
        {
            Drag = null;
            if (moved)
                Commit([n with { Position = DragAt }], n.Key);
        }
        else if (panning && leftPan && !moved)
            Select(
                Doc.Index.Pick(
                    Cam.World(down),
                    UiMetrics.PickRadius / Cam.Scale,
                    waysOnly: e.KeyModifiers.HasFlag(B.PickWay)
                )?.Data.Key
            );
        panning = false;
        e.Pointer.Capture(null);
        overlay.InvalidateVisual();
    }

    void Insert(Shape s, Point p)
    {
        int at = 0;
        double best = UiMetrics.InsertRadius / Cam.Scale;
        Point where = default;
        for (int i = 1; i < s.Points.Length; i++)
        {
            var q = Shape.Closest(p, s.Points[i - 1], s.Points[i]);
            var d = (q - p).ToVector().Length;
            if (d < best)
            {
                best = d;
                at = i;
                where = q;
            }
        }
        if (at == 0)
        {
            Select(s.Data.Key);
            return;
        }
        var node = Doc.Node(where);
        var ids = s.Data.Nodes.ToList();
        ids.Insert(at, node.Key.Id);
        Commit([node, s.Data with { Nodes = ids.ToArray() }], node.Key);
    }

    void Finish() => Finish(false);

    void Finish(bool close)
    {
        if (Mode is not (Tool.Way or Tool.Area))
            return;
        var ids = Draft.Select(n => n.Key.Id).ToList();
        bool area = Mode == Tool.Area;
        if (ids.Distinct().Count() < (area || close ? 3 : 2))
        {
            Status("Add more distinct nodes");
            return;
        }
        if ((close || area) && ids[^1] != ids[0])
            ids.Add(ids[0]);
        var way = Doc.Way(ids.ToArray(), area);
        var additions = Draft
            .Where(n => !Doc.Items.ContainsKey(n.Key))
            .DistinctBy(n => n.Key)
            .Append(way)
            .ToArray();
        SetMode(Tool.Select);
        Commit(additions, way.Key);
    }

    void Keys(object? sender, KeyEventArgs e)
    {
        if (busy || viewMenu.IsOpen)
            return;
        // File and help shortcuts also run from tag fields. Leave plain typing to the field.
        if (e.Source is TextBox && new Chord(e.Key, e.KeyModifiers).IsTypingKey)
            return;
        if (B.Save.Matches(e) || B.Export.Matches(e))
            Save(B.Export.Matches(e));
        else if (B.Open.Matches(e))
            Open();
        else if (B.Help.Matches(e))
            ShowSettings(true);
        else if (e.Source is TextBox)
        {
            if (!B.Discard.Matches(e))
                return;
            Inspect();
            overlay.Focus();
        }
        else if (B.World.Matches(e))
            WorldMap();
        else if (B.Fit.Matches(e))
            Fit();
        else if (B.ZoomIn.Matches(e))
            Zoom(1);
        else if (B.ZoomOut.Matches(e))
            Zoom(-1);
        else if (B.Undo.Matches(e) || B.Redo.Matches(e))
            History(B.Redo.Matches(e));
        else if (Cam.Overview)
        {
            if (B.Return.Matches(e))
                ReturnToEdit();
            else if (B.EditCenter.Matches(e))
                EditCenter();
            else
                return;
        }
        else if (B.Preset.Matches(e))
            OpenPresets();
        else if (B.Cancel.Matches(e))
        {
            panning = false;
            SetMode(Tool.Select);
        }
        else if (B.Finish.Matches(e))
            Finish();
        else if (B.Delete.Matches(e))
            Remove();
        else if (B.RemoveLast.Matches(e) && Draft.Count > 0)
        {
            Draft.RemoveAt(Draft.Count - 1);
            RefreshHint();
        }
        else
        {
            foreach (var tool in Enum.GetValues<Tool>())
                if (B.ForTool(tool).Matches(e))
                {
                    SetMode(tool);
                    e.Handled = true;
                    return;
                }
            return;
        }
        e.Handled = true;
    }
}
