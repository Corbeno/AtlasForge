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
public sealed partial class EditingPlugin : IAtlasPlugin, ISnappingService
{
    readonly EditingKeys bindings = new();
    const KeyModifiers PickWay = KeyModifiers.Alt;
    const KeyModifiers BypassSnap = KeyModifiers.Alt;

    Editor editor = null!;
    bool snap => editor.Preferences.Get("Snap", true);
    bool extendSelection;
    internal readonly Button[] modes = new Button[Enum.GetValues<Tool>().Length];
    Button? undo;
    Button? redo;
    Button finish = null!;
    Border? hintBox;
    readonly TextBlock hint = T("", UiMetrics.SmallFont, Palette.Text, true);

    string pluginId = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        pluginId = p.Id;
        p.Service<ISnappingService>(this);
        p.On(EditorEvent.Starting, e => editor = e);
        foreach (var tool in Enum.GetValues<Tool>())
            p.Command(bindings.ForTool(tool), e => e.SetMode(tool));
        p.Command(bindings.Undo, _ => History(false));
        p.Command(bindings.Redo, _ => History(true));
        Operations(p);
        p.Command(bindings.Finish, _ =>
        {
            if (transform != null)
                AcceptTransform();
            else
                Finish();
        });
        p.Command(bindings.Cancel, e =>
        {
            if (transform != null)
                StopPreview();
            else
                e.SetMode(Tool.Select);
        });
        p.Command(bindings.RemoveLast, e =>
        {
            if (e.Draft.Count > 0)
            {
                if (extension != null && e.Draft.Count == 1)
                {
                    e.SetMode(Tool.Select);
                    return;
                }
                e.Draft.RemoveAt(e.Draft.Count - 1);
                RefreshHint();
            }
        });
        p.Add(
            "history",
            UiSlot.HeaderLeft,
            e =>
            {
                undo = e.CommandButton("", "undo", bindings.Undo, flat: true);
                redo = e.CommandButton("", "redo", bindings.Redo, flat: true);
                UpdateHistory(e);
                return Row(4, Rule(true), undo, redo);
            },
            30
        );
        p.Add("drawing", UiSlot.Tools, _ => DrawingTools(), 10);
        p.Add("hint", UiSlot.Map, _ => DrawingHint());
        p.Add("delete", UiSlot.InspectorActions, e =>
            e.CommandButton("Delete", "trash", bindings.Delete, flat: true)
        );
        p.Settings("editing", "Editing", _ => EditingSettings(), 10);
        p.On(EditorEvent.DocumentChanged, UpdateHistory);
        p.On(EditorEvent.DocumentReplaced, UpdateHistory);
        p.On(EditorEvent.ToolChanged, e =>
        {
            extension = null;
            UpdateTool(e.Mode);
        });
        p.On(EditorEvent.OverviewChanged, _ => StopPreview());
        p.On(EditorEvent.Ready, _ => bindings.RemoveLast.PropertyChanged += ShortcutChanged);
        p.On(EditorEvent.Closed, _ => bindings.RemoveLast.PropertyChanged -= ShortcutChanged);
        p.Gesture("Insert a vertex", "Double-click edge");
        p.Gesture("Pick way through node", $"{PickWay} + click");
        p.Gesture("Finish drawing", "Double-click");
        p.Gesture("Bypass snapping", $"{BypassSnap} + click");
        p.Input((_, args) => EditPointer(args));
    }

    void ShortcutChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
        RefreshHint();

    void UpdateHistory(Editor host)
    {
        if (undo != null)
            undo.IsEnabled = host.Doc.UndoCount > 0;
        if (redo != null)
            redo.IsEnabled = host.Doc.RedoCount > 0;
    }

    /// <summary>Removes the last draft node if drawing. Otherwise steps through document history.</summary>
    /// <param name="forward">True to redo an edit or false to undo one.</param>
    void History(bool forward)
    {
        if (!editor.ApplyPendingEdits())
            return;
        if (editor.Draft.Count > 0)
        {
            if (extension != null && editor.Draft.Count == 1)
            {
                editor.SetMode(Tool.Select);
                return;
            }
            editor.Draft.RemoveAt(editor.Draft.Count - 1);
            RefreshHint();
            return;
        }
        editor.Doc.History(forward);
        editor.RefreshDocument();
        editor.Select(null);
    }

    void Place(KeyModifiers mods, int clicks)
    {
        if (editor.Mode == Tool.Point)
        {
            var node = editor.Doc.Node(editor.Camera.World(editor.Mouse));
            editor.SetMode(Tool.Select);
            editor.Commit([node], node.Key, origin: pluginId);
            return;
        }
        if (clicks >= 2 && editor.Draft.Count > 0)
        {
            Finish();
            return;
        }
        if (
            extension == null
            && editor.Draft.Count >= 3
            && (editor.Mouse - editor.Camera.Screen(editor.Draft[0].Position)).ToVector().Length < 10
        )
        {
            Finish(true);
            return;
        }
        var hit = SnapAt(editor.Mouse, mods);
        var n = hit?.Data ?? editor.Doc.Node(editor.Camera.World(editor.Mouse));
        if (editor.Draft.LastOrDefault()?.Key == n.Key && editor.Draft.Count >= 2)
        {
            Finish();
            return;
        }
        if (editor.Draft.LastOrDefault()?.Key != n.Key)
            editor.Draft.Add(n);
        RefreshHint();
    }

    /// <summary>Routes a map gesture to selection, node dragging or drawing in editing mode.</summary>
    void EditPointer(RoutedEventArgs args)
    {
        if (editor.Camera.Overview || editor.ActiveTool != null)
            return;
        if (args is PointerReleasedEventArgs release)
        {
            if (release.InitialPressMouseButton == MouseButton.Right)
            {
                if (
                    !editor.HasDragged
                    && editor.Mode == Tool.Select
                    && transform == null
                    && editor.ApplyPendingEdits()
                )
                {
                    var target = editor.Doc.Index.Pick(
                        editor.Camera.World(editor.PressPosition),
                        UiMetrics.PickRadius / editor.Camera.Scale,
                        waysOnly: release.KeyModifiers.HasFlag(PickWay)
                    );
                    if (target != null)
                    {
                        var key = target.Data.Key;
                        if (!editor.Selection.Contains(key))
                            editor.Select(key);
                        editor.OpenFeatureMenu();
                    }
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
        if (editor.Mode != Tool.Select)
        {
            Place(e.KeyModifiers, e.ClickCount);
            return;
        }
        if (transform != null)
        {
            AcceptTransform();
            return;
        }
        var shape = editor.Doc.Index.Pick(
            editor.Camera.World(editor.Mouse),
            UiMetrics.PickRadius / editor.Camera.Scale,
            waysOnly: e.KeyModifiers.HasFlag(PickWay)
        );
        extendSelection = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!extendSelection && shape?.Data.Key.Type == Kind.Node)
        {
            editor.Drag = shape.Data;
            editor.DragAt = editor.Drag.Position;
            editor.Select(editor.Drag.Key);
        }
        else
        {
            if (!extendSelection && shape != null && e.ClickCount == 2)
            {
                Insert(shape, editor.Camera.World(editor.Mouse));
                return;
            }
            if (!extendSelection && OnSelection(shape))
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
        if (hit != null)
            return editor.Selection.Contains(hit.Data.Key);
        var point = World;
        return editor.Selection.Any(key =>
            editor.Doc.Index.Shapes.TryGetValue(key, out var shape)
            && shape.Data.Area
            && shape.Box.Contains(point)
            && FeatureEdit.Inside(point, shape.Points.AsSpan())
        );
    }

    /// <summary>Finds a nearby node to reuse while drawing.</summary>
    /// <param name="p">Pointer position on the overlay.</param>
    /// <param name="mods">Held keys that may temporarily disable snapping.</param>
    /// <returns>The target node shape, or null when snapping is off or no node is close enough.</returns>
    public Shape? SnapAt(Point p, KeyModifiers mods) =>
        !snap || (mods & (BypassSnap | KeyModifiers.Shift)) != 0
            ? null
            : editor.Doc.Index.Pick(
                editor.Camera.World(p),
                UiMetrics.SnapRadius / editor.Camera.Scale,
                nodesOnly: true
            );

    /// <summary>Previews a dragged node or highlights the feature under the pointer.</summary>
    void HoverOrDrag(PointerEventArgs e, Point delta)
    {
        if (editor.Drag != null)
        {
            if (editor.HasDragged)
                editor.DragAt = Mercator.Clamp(editor.Drag.Position + delta / editor.Camera.Scale);
            editor.Surface.InvalidateVisual();
            return;
        }
        var previous = editor.Hover;
        editor.Hover =
            editor.Mode == Tool.Select
                ? editor.Doc.Index.Pick(
                    editor.Camera.World(editor.Mouse),
                    UiMetrics.PickRadius / editor.Camera.Scale,
                    waysOnly: e.KeyModifiers.HasFlag(PickWay)
                )
            : editor.Mode == Tool.Point ? null
            : SnapAt(editor.Mouse, e.KeyModifiers);
        if (editor.Hover != previous || editor.Draft.Count > 0)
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
                var hit = editor
                    .Doc.Index.Pick(
                        editor.Camera.World(editor.PressPosition),
                        UiMetrics.PickRadius / editor.Camera.Scale,
                        waysOnly: e.KeyModifiers.HasFlag(PickWay)
                    )
                    ?.Data.Key;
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
        if (editor.Drag is { } n)
        {
            editor.Drag = null;
            if (editor.HasDragged)
                editor.Commit([n with { Position = editor.DragAt }], n.Key, origin: pluginId);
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

    /// <summary>Completes the current draft using the active tool’s normal closing behavior.</summary>
    void Finish() => Finish(false);

    /// <summary>Checks that the draft has enough distinct nodes and saves the way and new nodes together.</summary>
    /// <param name="close">Join the last node to the first even for a way. Areas always close.</param>
    void Finish(bool close)
    {
        if (editor.Mode is not (Tool.Way or Tool.Area))
            return;
        var ids = editor.Draft.Select(n => n.Key.Id).ToList();
        bool area = editor.Mode == Tool.Area;
        if (ids.Distinct().Count() < (area || close ? 3 : 2))
        {
            hint.Text = "Add more distinct nodes";
            return;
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
        var additions = editor
            .Draft.Where(n => !editor.Doc.Items.ContainsKey(n.Key))
            .DistinctBy(n => n.Key)
            .Append(way)
            .ToArray();
        editor.SetMode(Tool.Select);
        editor.Commit(additions, way.Key, origin: pluginId);
    }

    void UpdateTool(Tool mode)
    {
        for (int i = 0; i < modes.Length; i++)
        {
            if (modes[i] == null)
                continue;
            bool active = editor.ActiveTool == null && i == (int)mode;
            modes[i].Background = active ? ActiveTool : Brushes.Transparent;
            var r = (StackPanel)modes[i].Content!;
            ((TextBlock)r.Children[1]).Foreground = active ? Mint : Palette.Text;
        }
        RefreshHint();
    }

    /// <summary>Updates drawing instructions, Finish availability and the draft preview.</summary>
    void RefreshHint()
    {
        if (hintBox == null)
            return;
        hintBox.IsVisible = !editor.Camera.Overview && (editor.Mode != Tool.Select || transform != null);
        if (transform != null)
        {
            finish.IsVisible = finish.IsEnabled = true;
            hint.Text = transform.Name + " · Click to apply";
            return;
        }
        finish.IsVisible = editor.Mode is Tool.Way or Tool.Area;
        finish.IsEnabled = editor.Draft.Count >= (editor.Mode == Tool.Area ? 3 : 2);
        hint.Text =
            editor.Mode == Tool.Point ? "Click to add a node"
            : editor.Draft.Count == 0 ? "Click to start drawing"
            : $"{editor.Draft.Count} nodes   ·   {bindings.RemoveLast.Keys} removes last";
        editor.Surface.InvalidateVisual();
    }

    /// <summary>Builds one button per tool and keeps the buttons in tool order.</summary>
    Control DrawingTools()
    {
        var tools = Row(3);
        for (int i = 0; i < modes.Length; i++)
        {
            var tool = (Tool)i;
            modes[i] = editor.CommandButton(
                tool.ToString(),
                tool.ToString().ToLowerInvariant(),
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
        hintBox = Card(
            Row(9, hint, finish, editor.CommandButton("", "close", bindings.Cancel, flat: true)),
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
            Toggle("Snap to existing nodes", snap, v => editor.SetPreference("Snap", v)),
            Note($"Hold {BypassSnap} while drawing to temporarily bypass snapping.")
        );

        return editing;
    }
}
