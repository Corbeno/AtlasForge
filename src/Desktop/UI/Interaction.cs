using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AtlasForge;

partial class Editor
{
    /// <summary>ID of the selected feature, or null. Use Doc.Find to read it and Select to change it.</summary>
    public Key? Selected => Selection.Count == 0 ? null : Selection[^1];

    /// <summary>Highlighted features in selection order. The last feature appears in the inspector.</summary>
    public IReadOnlyList<Key> Selection { get; private set; } = [];

    /// <summary>Feature under the pointer or the current snap target. Null when there is no target.</summary>
    public Shape? Hover;

    /// <summary>Last pointer position relative to the map overlay. Use Camera.World(Mouse) for map coordinates.</summary>
    public Point Mouse;

    /// <summary>Unfinished work belonging to the active tool, if any.</summary>
    public IPendingOperation? PendingOperation =>
        activeTool?.Tool is IPendingOperation { IsPending: true } op ? op : null;

    /// <summary>True if there are unsaved edits, an unfinished drawing or pending plugin changes.</summary>
    public bool Unsaved => Doc.Dirty || PendingOperation != null || HasPendingEdits;

    /// <summary>Map surface position where the current pointer gesture began.</summary>
    public Point PressPosition { get; private set; }

    /// <summary>True after the pointer moves past the click threshold. Reset on each press.</summary>
    public bool HasDragged { get; private set; }

    void ResetTool(string? id = null, bool useDefault = true, bool preserveSelection = false)
    {
        DeactivateTool();
        if (useDefault && !Camera.Overview)
            id ??= plugins.DefaultTool;
        Hover = null;
        overlay.Cursor = new(StandardCursorType.Arrow);
        if (!preserveSelection && (id == null || plugins.Tool(id)?.Options.PreserveSelection != true))
            Select(null);
        if (id != null && plugins.Tool(id) is { } entry && !entry.Owner.Suspended($"tool/{id}"))
        {
            activeTool = entry;
            ActiveTool = id;
            InvokeTool(tool => tool.Activate(this));
        }
        plugins.Notify(EditorEvent.ToolChanged, this);
        overlay.Focus();
    }

    /// <summary>Refreshes the inspector and map highlight. Resolve pending edits before switching features.</summary>
    /// <param name="k">Feature key to select, or null to clear the selection.</param>
    /// <remarks>This rebuilds the inspector even if the same feature is selected again.</remarks>
    public void Select(Key? k) => SelectMany(k.HasValue ? [k.Value] : []);

    /// <summary>Highlight several features and inspect the last one. Resolve pending edits first.</summary>
    /// <param name="keys">Keys to highlight. Duplicates are ignored. Pass an empty sequence to clear selection.</param>
    public void SelectMany(IEnumerable<Key> keys)
    {
        // Keys preserves insertion order and gives overlay Contains calls a hash lookup.
        var unique = new OrderedDictionary<Key, byte>();
        foreach (var key in keys)
            unique.TryAdd(key, 0);
        IReadOnlyList<Key> selection = unique.Keys;
        Key? k = selection.Count == 0 ? null : selection[^1];
        if (k != Selected)
            inspectorScroll.Offset = default;
        Selection = selection;
        RefreshInspector();
        plugins.Notify(EditorEvent.SelectionChanged, this);
        Counts();
        overlay.InvalidateVisual();
    }

    /// <summary>Applies a group of edits as one undo step, refreshes the map and sets the selection.</summary>
    /// <param name="items">New or updated features. Include any new nodes used by a new way.</param>
    /// <param name="focus">Feature key to select afterward, or null to clear the selection.</param>
    /// <param name="delete">Optional feature to remove. Other features must no longer reference it.</param>
    /// <remarks>DocumentChanged runs before the new selection is applied. Read the new focus in SelectionChanged.</remarks>
    /// <param name="origin">Plugin ID to report with this edit and its history.</param>
    public void Commit(IEnumerable<Feature> items, Key? focus, Feature? delete = null, string? origin = null)
    {
        Doc.Commit(items, delete, origin);
        RefreshDocument();
        Select(focus);
    }

    /// <summary>Apply a transaction for the current document and update the map and selection.</summary>
    /// <param name="transaction">Batch started on the current document after applying pending edits.</param>
    /// <param name="selection">Keys to highlight afterward. The editor skips deleted keys and inspects the last remaining key.</param>
    /// <exception cref="InvalidOperationException">The document changed, the batch is invalid or it already committed. Recheck the current data before retrying.</exception>
    public void Commit(EditTransaction transaction, IEnumerable<Key> selection)
    {
        if (!transaction.BelongsTo(Doc))
            throw new InvalidOperationException("The document was replaced.");
        var keys = selection.ToArray();
        transaction.Commit();
        RefreshDocument();
        SelectMany(keys.Where(k => Doc.Find(k) != null));
    }

    /// <summary>Records the starting pointer position before plugins handle the press.</summary>
    internal void Press(object? sender, PointerPressedEventArgs e)
    {
        if (busy)
            return;
        var pt = e.GetCurrentPoint(overlay);
        Mouse = PressPosition = pt.Position;
        HasDragged = false;
        overlay.Focus();
        RouteInput(e);
    }

    /// <summary>Updates pointer coordinates, lets plugins handle movement and tracks drag distance.</summary>
    internal void Move(object? sender, PointerEventArgs e)
    {
        Mouse = e.GetPosition(overlay);
        if ((Mouse - PressPosition).ToVector().Length > UiMetrics.DragThreshold)
            HasDragged = true;
        RouteInput(e);
    }

    /// <summary>Lets plugins finish the gesture before releasing the pointer and ending the pan.</summary>
    internal void Release(object? sender, PointerReleasedEventArgs e)
    {
        RouteInput(e);

        if (
            !e.Handled
            && !HasDragged
            && featureMenu == null
            && e.InitialPressMouseButton == MouseButton.Right
            && plugins.HasMenu("map")
        )
            OpenContextMenu("map");
        e.Pointer.Capture(null);
        overlay.InvalidateVisual();
    }

    /// <summary>Offers key presses to plugins first, then checks shortcuts while preserving normal text input.</summary>
    internal void Keys(object? sender, KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Escape && docking.CancelDrag())
        {
            e.Handled = true;
            return;
        }
        if (busy || viewMenu.IsOpen || featureMenu?.IsOpen == true)
            return;
        RouteInput(e);
        if (e.Handled || e.Source is TextBox && new Chord(e.Key, e.KeyModifiers).IsTypingKey)
            return;
        var scope =
            e.Source is TextBox ? ShortcutScope.TextInput
            : Camera.Overview ? ShortcutScope.Overview
            : ShortcutScope.Editing;
        e.Handled = plugins.Shortcut(this, e, scope);
    }
}
