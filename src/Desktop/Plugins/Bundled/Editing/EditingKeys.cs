using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class EditingKeys
{
    internal readonly HashSet<Shortcut> Navigation;

    static Shortcut GeometryAction(string id, string name, params Chord[] defaults) =>
        new("editing." + id, "Geometry", name, ShortcutScope.Editing, defaults);

    public readonly Shortcut Angles = GeometryAction(
        "angles",
        "Toggle angle snapping",
        new Chord(K.A, KeyModifiers.Shift)
    );

    internal EditingKeys()
    {
        Navigation =
        [
            ZoomSelection,
            Parent,
            Child,
            CycleParent,
            PreviousVertex,
            NextVertex,
            FirstVertex,
            LastVertex,
        ];
    }

    /// <summary>Switch to selection mode.</summary>
    public readonly Shortcut Select = new(
        nameof(Select),
        "Editing",
        "Select or drag",
        ShortcutScope.Editing,
        [new(K.D0)]
    );

    /// <summary>Start placing a point.</summary>
    public readonly Shortcut Point = new(
        nameof(Point),
        "Editing",
        "Add point",
        ShortcutScope.Editing,
        [new(K.D1), new(K.N)]
    );

    /// <summary>Start drawing a path.</summary>
    public readonly Shortcut Way = new(
        nameof(Way),
        "Editing",
        "Draw way",
        ShortcutScope.Editing,
        [new(K.D2), new(K.W)]
    );

    /// <summary>Start drawing a closed area.</summary>
    public readonly Shortcut Area = new(
        nameof(Area),
        "Editing",
        "Draw area",
        ShortcutScope.Editing,
        [new(K.D3)]
    );

    /// <summary>Remove the last draft node or undo the last edit.</summary>
    public readonly Shortcut Undo = new(
        nameof(Undo),
        "Editing",
        "Undo",
        ShortcutScope.Map,
        [new(K.Z, KeyModifiers.Control)]
    );

    /// <summary>Redo an edit when no drawing is in progress.</summary>
    public readonly Shortcut Redo = new(
        nameof(Redo),
        "Editing",
        "Redo",
        ShortcutScope.Map,
        [new(K.Y, KeyModifiers.Control), new(K.Z, KeyModifiers.Control | KeyModifiers.Shift)]
    );

    /// <summary>Delete selected features and all vertices used only by the deleted ways.</summary>
    public readonly Shortcut Delete = new(
        nameof(Delete),
        "Editing",
        "Delete selection",
        ShortcutScope.Editing,
        [new(K.Delete), new(K.Back, KeyModifiers.Control)]
    );

    /// <summary>Cancel the current drawing or clear the selection.</summary>
    public readonly Shortcut Cancel = new(
        nameof(Cancel),
        "Editing",
        "Cancel drawing or deselect",
        ShortcutScope.Editing,
        [new(K.Escape)]
    );

    /// <summary>Complete the current way or area.</summary>
    public readonly Shortcut Finish = new(
        nameof(Finish),
        "Editing",
        "Finish drawing",
        ShortcutScope.Editing,
        [new(K.Enter)]
    );

    /// <summary>Remove the last node of the unfinished drawing.</summary>
    public readonly Shortcut RemoveLast = new(
        nameof(RemoveLast),
        "Editing",
        "Remove last vertex",
        ShortcutScope.Editing,
        [new(K.Back)]
    );

    /// <summary>Open the selected feature's action menu.</summary>
    public readonly Shortcut FeatureMenu = new(
        nameof(FeatureMenu),
        "Selection",
        "Feature menu",
        ShortcutScope.Editing,
        [new(K.Apps), new(K.F10, KeyModifiers.Shift)]
    );

    public readonly Shortcut Place = new(
        nameof(Place),
        "Geometry",
        "Select or place at pointer",
        ShortcutScope.Editing,
        [new(K.Space)]
    );

    public readonly Shortcut Continue = new(
        nameof(Continue),
        "Geometry",
        "Continue line",
        ShortcutScope.Editing,
        [new(K.A)]
    );

    public readonly Shortcut Follow = new(
        nameof(Follow),
        "Geometry",
        "Follow adjacent way",
        ShortcutScope.Editing,
        [new(K.F)]
    );

    public readonly Shortcut ZoomSelection = new(
        nameof(ZoomSelection),
        "Selection",
        "Zoom to selection",
        ShortcutScope.Editing,
        [new(K.Z)]
    );

    public readonly Shortcut Parent = new(
        nameof(Parent),
        "Selection",
        "Select parent way",
        ShortcutScope.Editing,
        [new(K.Up, KeyModifiers.Control)]
    );

    public readonly Shortcut Child = new(
        nameof(Child),
        "Selection",
        "Select child node",
        ShortcutScope.Editing,
        [new(K.Down, KeyModifiers.Control)]
    );

    public readonly Shortcut CycleParent = new(
        nameof(CycleParent),
        "Selection",
        "Cycle parent way",
        ShortcutScope.Editing,
        [new(K.OemPipe), new(K.Pause)]
    );

    public readonly Shortcut PreviousVertex = new(
        nameof(PreviousVertex),
        "Selection",
        "Previous vertex",
        ShortcutScope.Editing,
        [new(K.OemOpenBrackets), new(K.Home)]
    );

    public readonly Shortcut NextVertex = new(
        nameof(NextVertex),
        "Selection",
        "Next vertex",
        ShortcutScope.Editing,
        [new(K.OemCloseBrackets), new(K.End)]
    );

    public readonly Shortcut FirstVertex = new(
        nameof(FirstVertex),
        "Selection",
        "First vertex",
        ShortcutScope.Editing,
        [new(K.OemOpenBrackets, KeyModifiers.Shift), new(K.PageUp)]
    );

    public readonly Shortcut LastVertex = new(
        nameof(LastVertex),
        "Selection",
        "Last vertex",
        ShortcutScope.Editing,
        [new(K.OemCloseBrackets, KeyModifiers.Shift), new(K.PageDown)]
    );

    /// <summary>Gets the built-in shortcut that activates a map tool.</summary>
    /// <param name="tool">Tool to look up.</param>
    public Shortcut ForTool(string tool) =>
        tool switch
        {
            Drawing.Select => Select,
            Drawing.Point => Point,
            Drawing.Way => Way,
            Drawing.Area => Area,
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };
}
