using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using K = Avalonia.Input.Key;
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
            : $"{Draft.Count} nodes   ·   Backspace removes last";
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
                Cam.Zoom = e.KeyModifiers.HasFlag(KeyModifiers.Shift)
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
        if (
            imagery.Active
            && pt.Properties.IsLeftButtonPressed
            && e.KeyModifiers.HasFlag(KeyModifiers.Control)
        )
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
            waysOnly: e.KeyModifiers.HasFlag(KeyModifiers.Alt)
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
        !snap || mods.HasFlag(KeyModifiers.Shift)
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
                    waysOnly: e.KeyModifiers.HasFlag(KeyModifiers.Alt)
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
                    waysOnly: e.KeyModifiers.HasFlag(KeyModifiers.Alt)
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
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == K.S)
        {
            Save(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == K.O)
        {
            Open();
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == K.F)
        {
            search.Focus();
            search.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Source is TextBox)
        {
            if (e.Key == K.Escape)
            {
                Inspect();
                overlay.Focus();
                e.Handled = true;
            }
            return;
        }
        if (busy)
            return;
        if (Cam.Overview && e.Key == K.Escape)
        {
            ReturnToEdit();
            e.Handled = true;
            return;
        }
        if (Cam.Overview && e.Key is K.Delete or K.N or K.A or K.W or K.S or K.Back)
            return;
        switch (e.Key)
        {
            case K.P when !ctrl:
                OpenPresets();
                break;
            case K.Z when ctrl:
                History(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;
            case K.Y when ctrl:
                History(true);
                break;
            case K.Escape:
                panning = false;
                SetMode(Tool.Select);
                break;
            case K.Enter:
                if (Cam.Overview)
                    EditCenter();
                else
                    Finish();
                break;
            case K.G:
                WorldMap();
                break;
            case K.Delete:
                Remove();
                break;
            case K.Back when Draft.Count > 0:
                Draft.RemoveAt(Draft.Count - 1);
                RefreshHint();
                break;
            case K.N:
                SetMode(Tool.Point);
                break;
            case K.S:
                SetMode(Tool.Select);
                break;
            case K.W:
                SetMode(Tool.Way);
                break;
            case K.A:
                SetMode(Tool.Area);
                break;
            case K.F:
                Fit();
                break;
            case K.OemPlus:
            case K.Add:
                Zoom(1);
                break;
            case K.OemMinus:
            case K.Subtract:
                Zoom(-1);
                break;
            case K.F1:
                Help();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    readonly List<(TextBox Key, TextBox Value)> rows = new();
    readonly StackPanel tags = Col(6);
    bool tagDirty;

    bool ApplyTags()
    {
        if (!tagDirty || Selected is not { } k || Doc.Find(k) is not { } f)
            return true;
        var edited = new Dictionary<string, string>();
        foreach (var row in rows)
        {
            string key = row.Key.Text?.Trim() ?? "";
            string value = row.Value.Text?.Trim() ?? "";
            if (key == "" && value == "")
                continue;
            if (
                key == ""
                || value == ""
                || key.Length > MapDefaults.MaxTagLength
                || value.Length > MapDefaults.MaxTagLength
                || !edited.TryAdd(key, value)
            )
            {
                Status(
                    $"Check tags · unique keys and values of 1–{MapDefaults.MaxTagLength} characters required"
                );
                row.Key.Focus();
                return false;
            }
        }
        tagDirty = false;
        if (edited.Count != f.Tags.Count || edited.Any(p => f.Get(p.Key) != p.Value))
            Commit([f with { Tags = edited }], k);
        return true;
    }

    void TagRow(string key, string value, bool focus = false)
    {
        var k = Field("Key", key);
        var v = Field("Value", value);
        rows.Add((k, v));
        k.FontSize = v.FontSize = 12;
        k.Padding = v.Padding = new(6, 7);
        if (key != "")
            ToolTip.SetTip(k, key);
        if (value != "")
            ToolTip.SetTip(v, value);
        k.TextChanging += (_, _) =>
        {
            if (k.Text != key)
                tagDirty = true;
        };
        v.TextChanging += (_, _) =>
        {
            if (v.Text != value)
                tagDirty = true;
        };
        k.KeyDown += (_, e) =>
        {
            if (e.Key == K.Enter)
            {
                v.Focus();
                e.Handled = true;
            }
        };
        v.KeyDown += (_, e) =>
        {
            if (e.Key == K.Enter)
            {
                ApplyTags();
                e.Handled = true;
            }
        };
        Grid grid = null!;
        var remove = Btn(
            "",
            () =>
            {
                rows.Remove((k, v));
                tags.Children.Remove(grid);
                tagDirty = true;
            },
            "close",
            "Remove tag",
            flat: true
        );
        k.Margin = new(0, 0, 4, 0);
        grid = Columns("1*,1.14*,Auto", k, v, remove);
        tags.Children.Add(grid);
        if (focus)
        {
            k.Focus();
            k.BringIntoView();
        }
    }

    void Inspect()
    {
        inspector.Children.Clear();
        tags.Children.Clear();
        rows.Clear();
        tagDirty = false;
        void Add(Control c) => inspector.Children.Add(c);
        if (Selected is not { } key || Doc.Find(key) is not { } f)
        {
            Add(
                Card(
                    Col(
                        9,
                        Row(
                            9,
                            Icon(Mode.ToString().ToLowerInvariant(), Mint, 21),
                            T(
                                Mode == Tool.Select ? "Select a feature"
                                    : Mode == Tool.Point ? "Place a point"
                                    : $"Draw {Mode.ToString().ToLowerInvariant()}",
                                UiMetrics.SectionFont,
                                Palette.Text,
                                true
                            )
                        ),
                        Note(
                            Mode == Tool.Select
                                ? "Click a node, line, or area to inspect its tags. Drag a node to move it."
                            : Mode == Tool.Point ? "Click the map to create a node. Add its tags here."
                            : "Click to add vertices. Snap to existing nodes or hold Shift to draw freely. Press Enter to finish."
                        )
                    ),
                    Base,
                    15
                )
            );
            Add(Section("Map controls"));
            void Guide(string title, string keys) =>
                Add(
                    Columns(
                        "*,Auto",
                        T(title, UiMetrics.BodyFont, Muted),
                        T(keys, UiMetrics.SmallFont, Palette.Text, true)
                    )
                );
            Guide("Pan", "Drag map");
            Guide("Pan while drawing", "Right drag");
            Guide("Zoom", "Scroll");
            Guide("Insert vertex", "Double-click edge");
            Guide("Pick way through node", "Alt + click");
            Add(Rule());
            Add(Section("Workspace"));
            Add(Row(8, Icon("layers", Mint), T(documentName, UiMetrics.BodyFont, Palette.Text, true)));
            Add(
                Note(
                    $"Press G for the world map. Scroll to zoom or enter latitude, longitude above. Live editing starts at zoom {Camera.EditingZoom}."
                )
            );
            Add(Row(6, Btn("New live map", NewLive, "globe")));
            Add(Rule());
            Add(Section("Vertex colors"));
            Add(
                Note(
                    "White vertices belong to one way. Gray marks shared vertices. Colored rings mark tagged nodes."
                )
            );
            return;
        }
        var title = T(f.Title, 19, Palette.Text, true);
        ToolTip.SetTip(title, f.Title);
        Add(
            Columns(
                "*,Auto",
                title,
                Btn(
                    "",
                    () =>
                    {
                        if (ApplyTags())
                            Select(null);
                    },
                    "close",
                    "Deselect",
                    flat: true
                )
            )
        );
        Add(
            T(
                $"{key}   ·   {(f.Version == 0 ? "New" : $"v{f.Version}")}   ·   {f.Action ?? "Unchanged"}",
                UiMetrics.SmallFont,
                Mint,
                true
            )
        );
        UpdatePresetCard();
        Add(presetCard);
        if (key.Type == Kind.Node)
        {
            Add(T(Mercator.Format(f.Position), UiMetrics.BodyFont, Muted));
            var parents = Doc.Users(key).Where(k => k.Type == Kind.Way).ToArray();
            if (parents.Length > 0)
            {
                Add(Section($"Connected ways  ·  {parents.Length}"));
                foreach (var parent in parents.Take(3))
                {
                    var b = Btn(
                        Doc.Find(parent)!.Title,
                        () =>
                        {
                            if (ApplyTags())
                                Select(parent);
                        },
                        "way"
                    );
                    b.MaxWidth = 272;
                    Add(b);
                }
            }
        }
        else
        {
            var pts = Doc.Index.Shapes[key].Points;
            double length = 0;
            double area = 0;
            for (int i = 1; i < pts.Length; i++)
            {
                var a = pts[i - 1] - pts[0];
                var b = pts[i] - pts[0];
                length += (a - b).ToVector().Length;
                area += a.X * b.Y - a.Y * b.X;
            }
            var scale = Mercator.Meters(pts[0]);
            Add(
                T(
                    $"{pts.Length - (f.Closed ? 1 : 0)} vertices   ·   {length * scale:N1} m"
                        + (f.Area ? $"   ·   {Math.Abs(area) * scale * scale / 2:N0} m²" : ""),
                    UiMetrics.BodyFont,
                    Muted
                )
            );
        }
        Add(Rule());
        Add(
            Columns(
                "*,Auto",
                Section($"Tags  ·  {f.Tags.Count}"),
                Btn("Add", () => TagRow("", "", true), "plus", flat: true)
            )
        );
        foreach (
            var pair in f.Tags.OrderBy(p =>
                p.Key switch
                {
                    "name" => 0,
                    "building" or "highway" or "amenity" or "natural" or "shop" or "leisure" => 1,
                    _ => 2,
                }
            )
        )
            TagRow(pair.Key, pair.Value);
        if (f.Tags.Count == 0)
            TagRow("", "");
        Add(tags);
        Add(
            Row(
                8,
                Btn("Apply tags", () => ApplyTags(), "check", accent: true),
                Btn("Delete", Remove, "trash")
            )
        );
        Add(Note("Enter applies a value. Changes also apply when switching features."));
    }
}
