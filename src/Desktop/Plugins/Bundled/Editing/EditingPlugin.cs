using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

/// <summary>Registers drawing tools, editing commands and pointer gestures.</summary>
public sealed partial class EditingPlugin : IAtlasPlugin, ISnappingService, IAreaToolFactory
{
    internal readonly List<Feature> Draft = [];
    Feature? Drag;
    Point DragAt;
    bool OwnsTool => editor.CurrentTool is DrawingTool;

    IEditorTool IAreaToolFactory.CreateAreaTool(IAreaDrawing behavior) =>
        new DrawingTool(this, Drawing.Area) { Behavior = behavior };

    sealed class DrawingTool(EditingPlugin owner, string id) : IEditorTool, IPendingOperation
    {
        internal IAreaDrawing? Behavior { get; init; }
        internal bool IsArea => id == Drawing.Area;

        public void Activate(Editor editor) =>
            editor.Surface.Cursor = new(
                id == Drawing.Select ? StandardCursorType.Arrow : StandardCursorType.Cross
            );

        public void Input(Editor editor, RoutedEventArgs args) => owner.EditPointer(args);

        public void CaptureLost(Editor editor)
        {
            if (owner.Drag != null)
            {
                owner.Drag = null;
                owner.EndMotion();
                owner.previewSnap = null;
                editor.Hover = null;
            }
        }

        public void Deactivate(Editor editor)
        {
            owner.Drag = null;
            owner.ClearDraft();
            owner.StopPreview();
        }

        public void Cancel(Editor editor) => Cancel();

        public void Cancel()
        {
            if (owner.transform != null)
                owner.StopPreview();
            else if (owner.AreaDrawing != null && owner.Draft.Count > 0)
            {
                owner.ClearDraft();
                owner.RefreshHint();
            }
            else
                owner.editor.FinishTool();
        }

        public bool IsPending => owner.Draft.Count > 0 || owner.Drag != null || owner.transform != null;
        public bool CanCommit =>
            owner.transform != null
            || owner.Draft.DistinctBy(n => n.Key).Count() >= (id == Drawing.Area ? 3 : 2);

        public void Commit()
        {
            if (CanCommit)
            {
                if (owner.transform != null)
                    owner.AcceptTransform();
                else
                    owner.Finish();
            }
        }

        public (Cell Cell, Mesh Mesh)? PreviewMesh =>
            owner.motion?.Preview(owner.editor.Map.BuildMesh)
            ?? (id == Drawing.Way ? owner.LinePreview() : null);

        public IEnumerable<Point> PreviewPoints =>
            owner.refinementPath.Length > 0
                ? owner.refinementPath
                : owner.motion?.Positions.Values ?? owner.Draft.Select(n => n.Position);
    }

    UiIcon selectIcon = null!;
    readonly EditingKeys bindings = new();
    const KeyModifiers PickWay = KeyModifiers.Alt;
    const KeyModifiers BypassSnap = KeyModifiers.Alt;

    Editor editor = null!;
    bool snap => editor.Preferences.Get("Snap", true);
    bool extendSelection;
    internal readonly Button[] modes = new Button[Drawing.All.Length];
    Button finish = null!;
    Border? hintBox;
    readonly TextBlock hint = T("", UiMetrics.SmallFont, Palette.Text, true);

    string pluginId = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        pluginId = p.Id;
        selectIcon = p.Icon("editing.select", GetType().Assembly, "AtlasForge.Icons.select.svg");
        p.Service<ISnappingService>(this);
        p.Service<IAreaToolFactory>(this);
        p.Overlay("editing.selection", 175, DrawSelection);
        var count = T("0 selected", UiMetrics.SmallFont, Palette.Mint, true);
        p.Add("editing.selected", UiSlot.Status, _ => count, 5);
        p.On(EditorEvent.SelectionChanged, e => count.Text = $"{e.Selection.Count:N0} selected");
        p.Overlay("editing.draft", 400, DrawDraft);
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            e.Surface.PointerExited += LeaveMap;
        });
        p.On(EditorEvent.DocumentReplaced, _ =>
        {
            highlights.Clear();
            selectionView.Clear();
        });
        p.On(EditorEvent.SelectionChanged, _ => selectionView.Clear());
        p.On(EditorEvent.Closed, e =>
        {
            if (vertexDisplay != null)
                vertexDisplay.Changed -= selectionView.Clear;
            selectionView.Clear();
            highlights.Clear();
            motion?.Dispose();
            motion = null;
            e.Surface.PointerExited -= LeaveMap;
        });
        foreach (var tool in Drawing.All)
        {
            p.Tool(
                tool,
                new DrawingTool(this, tool),
                tool == Drawing.Select,
                new() { DiscardOnModeSwitch = tool is Drawing.Way or Drawing.Area }
            );
            p.Command(bindings.ForTool(tool), e => e.ActivateTool(tool));
        }
        p.Command(bindings.Undo, _ => History(false));
        p.Command(bindings.Redo, _ => History(true));
        Operations(p);
        Relations(p);
        p.Command(bindings.Finish, _ =>
        {
            if (transform != null)
                AcceptTransform();
            else
                Finish();
        });
        p.Command(bindings.Cancel, e => e.CancelTool());
        p.Command(bindings.RemoveLast, _ => RemoveLast());
        p.Add("drawing", UiSlot.Tools, _ => DrawingTools(), 10);
        p.Add("hint", UiSlot.Map, _ => DrawingHint());
        p.Settings("editing", "Editing", _ => EditingSettings(), 10);
        p.On(EditorEvent.ToolChanged, e =>
        {
            extension = null;
            UpdateTool(e.ActiveTool);
        });
        p.On(EditorEvent.OverviewChanged, _ => StopPreview());
        p.On(EditorEvent.Ready, e =>
        {
            mapStyle = e.StyleResolver();
            vertexDisplay = e.GetService<IVertexDisplay>();
            if (vertexDisplay != null)
                vertexDisplay.Changed += selectionView.Clear;
            bindings.RemoveLast.PropertyChanged += ShortcutChanged;
        });
        p.On(EditorEvent.Closed, _ => bindings.RemoveLast.PropertyChanged -= ShortcutChanged);
        p.Gesture("Insert a vertex", "Double-click edge");
        p.Gesture("Pick way through node", $"{PickWay} + click");
        p.Gesture("Finish drawing", "Double-click");
        p.Gesture("Bypass snapping", $"{BypassSnap} + click");
    }

    void ShortcutChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
        RefreshHint();

    void RemoveLast()
    {
        if (Draft.Count == 0)
            return;
        if (extension != null && Draft.Count == 1)
        {
            editor.FinishTool();
            return;
        }
        Draft.RemoveAt(Draft.Count - 1);
        RefreshHint();
    }

    void History(bool forward)
    {
        if (!editor.ApplyPendingEdits())
            return;
        if (Draft.Count > 0)
        {
            if (!forward)
                RemoveLast();
            return;
        }
        try
        {
            editor.Doc.History(forward);
        }
        catch (InvalidOperationException ex)
        {
            _ = editor.Alert(forward ? "Cannot redo" : "Cannot undo", ex.Message);
            return;
        }
        editor.RefreshDocument();
        editor.Select(null);
    }

    bool DrawingArea => editor.CurrentTool is DrawingTool { IsArea: true };
    IAreaDrawing? AreaDrawing => (editor.CurrentTool as DrawingTool)?.Behavior;

    Point DraftPosition(SnapTarget? hit)
    {
        var candidate = hit?.Position ?? editor.Camera.World(editor.Mouse);
        if (AreaDrawing != null)
            return AreaDrawing.Project(Draft.AsReadOnly(), candidate);
        if (Angles && hit == null && Draft.Count > 0 && !bypassAngle)
        {
            var basis =
                Draft.Count > 1 ? AtlasForge.Core.Geometry.Angle(Draft[^1].Position - Draft[^2].Position) : 0;
            return Mercator.Clamp(FeatureEdit.AngleSnap(Draft[^1].Position, candidate, basis));
        }
        return candidate;
    }

    bool bypassAngle;

    void Place(KeyModifiers mods, int clicks)
    {
        bypassAngle = (mods & (BypassSnap | KeyModifiers.Shift)) != 0;
        if (editor.ActiveTool == Drawing.Point)
        {
            var target = Target(World, mods);
            var node = target is { IsNode: true }
                ? target.Shape.Data
                : editor.Doc.Node(target?.Position ?? World);
            editor.FinishTool();
            if (target is { IsNode: true })
                editor.Select(node.Key);
            else
                editor.Commit(
                    target == null ? [node] : [node, target.Insert(node)],
                    node.Key,
                    origin: pluginId
                );
            return;
        }
        if (clicks >= 2 && Draft.Count > 0)
        {
            Finish();
            return;
        }
        if (
            extension == null
            && Draft.Count >= 3
            && (editor.Mouse - editor.Camera.Screen(Draft[0].Position)).ToVector().Length < 10
        )
        {
            Finish(true);
            return;
        }
        var hit = Target(World, mods);
        if (editor.ActiveTool == Drawing.Way)
            previewSnap = hit;
        var position = DraftPosition(hit);
        if (AreaDrawing != null && Draft.Count >= 3 && position == Draft[0].Position)
        {
            Finish(true);
            return;
        }
        var n =
            hit is { IsNode: true } && hit.Position == position ? hit.Shape.Data : editor.Doc.Node(position);
        if (AreaDrawing != null && Draft.LastOrDefault()?.Position == position)
            return;
        if (Draft.LastOrDefault()?.Key == n.Key && Draft.Count >= 2)
        {
            Finish();
            return;
        }
        if (Draft.LastOrDefault()?.Key != n.Key)
        {
            Draft.Add(n);
            if (hit is { IsNode: false } && hit.Position == position)
                edgeHits[n.Key] = hit;
        }
        RefreshHint();
    }

    Shape? PickAt(Point position, KeyModifiers modifiers) => PickAt(position, modifiers, out _);

    Shape? PickAt(Point position, KeyModifiers modifiers, out bool selectOnly)
    {
        var waysOnly = modifiers.HasFlag(PickWay);
        if (
            editor.PickOverlay(position, waysOnly ? Kind.Way : null) is { } key
            && editor.Doc.Find(key) is { } target
        )
        {
            if (editor.Doc.Index.Shapes.TryGetValue(key, out var shape))
            {
                selectOnly = key.Type != Kind.Node;
                return shape;
            }
            selectOnly = true;
            var point = editor.Camera.World(position);
            return new(target, [point], new Rect(point, default(Size)));
        }
        var hit = editor.Doc.Index.Pick(
            editor.Camera.World(position),
            UiMetrics.PickRadius / editor.Camera.Scale,
            waysOnly: waysOnly,
            areaInset: RenderMetrics.AreaInset(editor.Camera.Zoom) / editor.Camera.Scale
        );
        selectOnly = hit?.Data.Key.Type == Kind.Relation;
        return hit;
    }

    /// <summary>Routes a map gesture to selection, node dragging or drawing in editing mode.</summary>
    void EditPointer(RoutedEventArgs args)
    {
        if (editor.Camera.Overview || !OwnsTool)
            return;
        if (args is PointerReleasedEventArgs release)
        {
            if (release.InitialPressMouseButton == MouseButton.Right)
            {
                if (
                    !editor.HasDragged
                    && AreaDrawing == null
                    && (editor.ActiveTool == Drawing.Way || DrawingArea)
                )
                {
                    editor.OpenContextMenu("editing.drawing");
                    return;
                }
                if (
                    !editor.HasDragged
                    && editor.ActiveTool == Drawing.Select
                    && transform == null
                    && editor.ApplyPendingEdits()
                )
                {
                    var target = PickAt(editor.PressPosition, release.KeyModifiers);
                    if (target != null)
                        editor.OpenFeatureMenu(target.Data.Key);
                }
                return;
            }
            if (release.InitialPressMouseButton == MouseButton.Left)
                EndEdit(release);
            return;
        }
        if (args is PointerEventArgs move && move.RoutedEvent == InputElement.PointerMovedEvent)
        {
            var buttons = move.GetCurrentPoint(editor.Surface).Properties;
            if (buttons.IsRightButtonPressed || buttons.IsMiddleButtonPressed)
                return;
            if (transform != null)
            {
                refinementMods = move.KeyModifiers;
                if (transform != bindings.Simplify)
                    ShowPreview();
                return;
            }
            if (boxing)
            {
                if (!editor.HasDragged)
                    return;
                preview.Box = new Rect(editor.PressPosition, editor.Mouse).Normalize();
                preview.InvalidateVisual();
                return;
            }
            HoverOrDrag(move, editor.Mouse - editor.PressPosition);
            return;
        }
        if (
            args is not PointerPressedEventArgs e
            || e.GetCurrentPoint(editor.Surface).Properties.PointerUpdateKind
                != PointerUpdateKind.LeftButtonPressed
        )
            return;
        e.Handled = true;
        if (!editor.ApplyPendingEdits())
            return;
        if (editor.ActiveTool != Drawing.Select)
        {
            Place(e.KeyModifiers, e.ClickCount);
            return;
        }
        if (transform != null)
        {
            refinementMods = e.KeyModifiers;
            AcceptTransform();
            return;
        }
        var shape = PickAt(editor.Mouse, e.KeyModifiers, out var selectOnly);
        extendSelection = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!selectOnly && !extendSelection && shape?.Data.Key.Type == Kind.Node)
        {
            Drag = shape.Data;
            DragAt = Drag.Position;
            editor.Select(Drag.Key);
        }
        else
        {
            if (!extendSelection && shape != null && e.ClickCount == 2)
            {
                if (selectOnly)
                    editor.Select(shape.Data.Key);
                else
                    Insert(shape, editor.Camera.World(editor.Mouse));
                return;
            }
            if (!selectOnly && !extendSelection && OnSelection(shape))
            {
                draggingSelection = true;
                anchor = World;
                transform = bindings.Move;
            }
            else
                boxing = true;
        }
        e.Pointer.Capture(editor.Surface);
    }

    bool OnSelection(Shape? hit)
    {
        if (editor.Selection.Any(k => k.Type == Kind.Relation))
            return false;
        if (hit != null)
            return editor.Selection.Contains(hit.Data.Key);
        var point = World;
        return editor.Selection.Any(key =>
            editor.Doc.Index.Shapes.TryGetValue(key, out var shape)
            && shape.IsArea
            && shape.Box.Contains(point)
            && Shape.Inside(point, shape.Points.AsSpan())
        );
    }

    /// <summary>Finds a nearby node to reuse while drawing.</summary>
    /// <param name="p">Pointer position on the overlay.</param>
    /// <param name="mods">Held keys that may temporarily disable snapping.</param>
    /// <returns>The target node shape, or null when snapping is off or no node is close enough.</returns>
    public Shape? SnapAt(Point p, KeyModifiers mods) =>
        !CanSnap(mods)
            ? null
            : editor.Doc.Index.Pick(
                editor.Camera.World(p),
                UiMetrics.SnapRadius / editor.Camera.Scale,
                nodesOnly: true
            );

    void LeaveMap(object? sender, PointerEventArgs args)
    {
        if (OwnsTool && Drag == null && editor.Hover != null)
        {
            previewSnap = null;
            editor.Hover = null;
            RequestLinePreview();
            editor.Surface.InvalidateVisual();
        }
    }

    /// <summary>Previews a dragged node or highlights the feature under the pointer.</summary>
    void HoverOrDrag(PointerEventArgs e, Point delta)
    {
        if (Drag != null)
        {
            if (editor.HasDragged)
            {
                motion ??= BeginMotion([Drag]);
                PreviewDrag(delta, e.KeyModifiers);
                motion.Update(_ => DragAt);
                editor.Map.RequestNextFrameRendering();
            }
            editor.Surface.InvalidateVisual();
            return;
        }
        var previous = editor.Hover;
        bypassAngle = (e.KeyModifiers & (BypassSnap | KeyModifiers.Shift)) != 0;
        var priorSnap = previewSnap;
        previewSnap = editor.ActiveTool == Drawing.Select ? null : Target(World, e.KeyModifiers);
        editor.Hover =
            editor.ActiveTool == Drawing.Select ? PickAt(editor.Mouse, e.KeyModifiers) : previewSnap?.Shape;
        RequestLinePreview();
        if (editor.Hover != previous || priorSnap != previewSnap || Draft.Count > 0)
            editor.Surface.InvalidateVisual();
    }

    /// <summary>Saves a dragged node’s new position or selects the feature under a stationary click.</summary>
    void EndEdit(PointerReleasedEventArgs e)
    {
        if (boxing || draggingSelection)
        {
            if (draggingSelection)
            {
                if (editor.HasDragged)
                {
                    AcceptTransform();
                    return;
                }
                StopPreview();
            }
            boxing = false;
            preview.Box = null;
            preview.InvalidateVisual();
            if (editor.HasDragged)
                SelectGroup();
            else
            {
                var hit = PickAt(editor.PressPosition, e.KeyModifiers)?.Data.Key;
                if (!extendSelection)
                    editor.Select(hit);
                else if (hit is { } key)
                    editor.SelectMany(
                        editor.Selection.Contains(key)
                            ? editor.Selection.Where(id => id != key)
                            : editor.Selection.Append(key)
                    );
            }
            return;
        }
        if (Drag is { } n)
        {
            if (editor.HasDragged)
                Drop(n, e);
            else
                Drag = null;
        }
    }

    /// <summary>Adds a node to the nearest segment of a way. Selects the way if no segment is close enough.</summary>
    /// <param name="s">Way shape picked on the map.</param>
    /// <param name="p">Click position in world coordinates.</param>
    void Insert(Shape s, Point p)
    {
        int at = 0;
        double best = UiMetrics.InsertRadius / editor.Camera.Scale;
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
            editor.Select(s.Data.Key);
            return;
        }
        var node = editor.Doc.Node(where);
        var ids = s.Data.Nodes.ToList();
        ids.Insert(at, node.Key.Id);
        editor.Commit([node, s.Data with { Nodes = [.. ids] }], node.Key, origin: pluginId);
    }

    /// <summary>Checks that the draft has enough distinct nodes and saves the way and new nodes together.</summary>
    /// <param name="close">Join the last node to the first even for a way. Areas always close.</param>
    void Finish(bool close = false)
    {
        if (editor.ActiveTool != Drawing.Way && !DrawingArea)
            return;
        var ids = Draft.Select(n => n.Key.Id).ToList();
        bool area = DrawingArea;
        if (ids.Distinct().Count() < (area || close ? 3 : 2))
        {
            hint.Text = "Add more distinct nodes";
            return;
        }
        var connections = Draft
            .Where(n => edgeHits.ContainsKey(n.Key))
            .Select(n => (Node: n, Hit: edgeHits[n.Key]))
            .ToArray();
        if (connections.Any(pair => !pair.Hit.MatchesEdge(editor.Doc)))
        {
            hint.Text = "A snapped edge changed. Remove the affected vertex and place it again.";
            return;
        }
        var policy = AreaDrawing;
        Feature? corner = null;
        if (policy?.ClosingCorner(Draft.AsReadOnly()) is { } extra)
        {
            corner = editor.Doc.Node(extra);
            ids.Add(corner.Key.Id);
        }
        if ((close || area) && ids[^1] != ids[0])
            ids.Add(ids[0]);
        var way =
            extension == null
                ? editor.Doc.Way(ids.ToArray(), area)
                : extension with
                {
                    Nodes = prepend
                        ? [.. ids.AsEnumerable().Reverse().SkipLast(1), .. extension.Nodes]
                        : [.. extension.Nodes, .. ids.Skip(1)],
                };
        if (policy != null)
            way = way with { Tags = policy.Tags };
        var additions = Draft
            .Concat(corner == null ? [] : new[] { corner })
            .Where(n => !editor.Doc.Items.ContainsKey(n.Key))
            .DistinctBy(n => n.Key)
            .Concat(SnapTarget.InsertDraft(connections))
            .Append(way)
            .ToArray();
        editor.Doc.Commit(additions, origin: pluginId);
        if (policy?.KeepActiveAfterDrawing == true)
        {
            ClearDraft();
            RefreshHint();
        }
        else
            editor.FinishTool();
        editor.RefreshDocument();
        editor.Select(policy?.SelectAfterDrawing == false ? null : way.Key);
    }

    void UpdateTool(string? mode)
    {
        for (int i = 0; i < modes.Length; i++)
        {
            if (modes[i] == null)
                continue;
            bool active = Drawing.All[i] == mode;
            modes[i].Background = active ? ActiveTool : Brushes.Transparent;
            var r = (StackPanel)modes[i].Content!;
            ((TextBlock)r.Children[1]).Foreground = active ? Mint : Palette.Text;
        }
        RefreshHint();
    }

    /// <summary>Updates drawing instructions, Finish availability and the draft preview.</summary>
    void RefreshHint()
    {
        previewCount = 0;
        RequestLinePreview();
        if (hintBox == null)
            return;
        if (toleranceControls != null)
            toleranceControls.IsVisible = transform == bindings.Simplify;
        hintBox.IsVisible =
            OwnsTool && !editor.Camera.Overview && (editor.ActiveTool != Drawing.Select || transform != null);
        if (transform != null)
        {
            finish.IsVisible = finish.IsEnabled =
                transform != bindings.Accuracy && transform != bindings.SplitMode;
            hint.Text = transform.Name + " · Click to apply";
            return;
        }
        finish.IsVisible = editor.ActiveTool == Drawing.Way || DrawingArea;
        finish.IsEnabled = Draft.Count >= (DrawingArea ? 3 : 2);
        hint.Text =
            editor.ActiveTool == Drawing.Point ? "Click to add a node"
            : Draft.Count == 0 ? "Click to start drawing"
            : $"{Draft.Count} nodes   ·   {bindings.RemoveLast.Keys} removes last";
        if (Angles && AreaDrawing == null && editor.ActiveTool != Drawing.Point)
            hint.Text += " · 45° snap";
        editor.Surface.InvalidateVisual();
    }

    /// <summary>Builds one button per tool and keeps the buttons in tool order.</summary>
    Control DrawingTools()
    {
        var tools = Row(3);
        for (int i = 0; i < modes.Length; i++)
        {
            var tool = Drawing.All[i];
            modes[i] = editor.CommandButton(
                bindings.ForTool(tool).Id,
                tool == Drawing.Select ? selectIcon : (UiIcon)bindings.ForTool(tool).Id.ToLowerInvariant(),
                bindings.ForTool(tool),
                flat: true
            );
            tools.Children.Add(modes[i]);
        }

        return tools;
    }

    /// <summary>Groups drawing instructions with the Finish and Cancel commands.</summary>
    Control DrawingHint()
    {
        finish = editor.CommandButton("Finish", "check", bindings.Finish, true);
        toleranceControls = Row(3, Btn("−", () => AdjustTolerance(0.5)), Btn("+", () => AdjustTolerance(2)));
        hintBox = Card(
            Row(
                9,
                hint,
                toleranceControls,
                finish,
                editor.CommandButton("", "close", bindings.Cancel, flat: true)
            ),
            Palette.Panel,
            6
        );
        hintBox.HorizontalAlignment = HorizontalAlignment.Center;
        hintBox.VerticalAlignment = VerticalAlignment.Bottom;
        hintBox.Margin = new(0, 0, 0, 46);

        return hintBox;
    }

    /// <summary>Adds the snapping preference and explains how to bypass it.</summary>
    Control EditingSettings()
    {
        var editing = Col(
            12,
            Section("Drawing"),
            Toggle("Snap to nodes and ways", snap, v => editor.SetPreference("Snap", v)),
            Toggle("Snap drawing to 45° increments", Angles, v => editor.SetPreference("editing.angles", v)),
            Note($"Hold {BypassSnap} or Shift while drawing or dragging a node to bypass snapping.")
        );

        return editing;
    }
}
