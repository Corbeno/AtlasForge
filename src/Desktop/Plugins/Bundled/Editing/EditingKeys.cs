using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class EditingKeys
{
    internal readonly IReadOnlyDictionary<Shortcut, Avalonia.Point> Nudges;
    internal readonly IReadOnlyDictionary<Shortcut, double> ScaleFactors;
    internal readonly HashSet<Shortcut> Navigation;

    static Shortcut GeometryAction(string id, string name, params Chord[] defaults) =>
        new("editing." + id, "Geometry", name, ShortcutScope.Editing, defaults);

    public readonly Shortcut Join = GeometryAction(
        "join",
        "Join node to way",
        new Chord(K.J, KeyModifiers.Shift)
    );
    public readonly Shortcut Project = GeometryAction(
        "project",
        "Move node onto way",
        new Chord(K.N, KeyModifiers.Shift)
    );
    public readonly Shortcut Detach = GeometryAction(
        "detach",
        "Disconnect node from way",
        new Chord(K.D, KeyModifiers.Shift)
    );
    public readonly Shortcut Intersections = GeometryAction(
        "intersections",
        "Add nodes at intersections",
        new Chord(K.I, KeyModifiers.Shift)
    );
    public readonly Shortcut DeleteSegment = GeometryAction(
        "deleteSegment",
        "Delete segment",
        new Chord(K.Delete, KeyModifiers.Shift)
    );
    public readonly Shortcut SplitHere = GeometryAction(
        "splitHere",
        "Split here",
        new Chord(K.X, KeyModifiers.Shift)
    );
    public readonly Shortcut SplitMode = GeometryAction(
        "splitMode",
        "Split mode",
        new Chord(K.T, KeyModifiers.Shift)
    );
    public readonly Shortcut Duplicate = GeometryAction(
        "duplicate",
        "Duplicate",
        new Chord(K.D, KeyModifiers.Control)
    );
    public readonly Shortcut Accuracy = GeometryAction(
        "accuracy",
        "Improve way accuracy",
        new Chord(K.W, KeyModifiers.Shift)
    );
    public readonly Shortcut Simplify = GeometryAction(
        "simplify",
        "Simplify way",
        new Chord(K.Y, KeyModifiers.Shift)
    );
    public readonly Shortcut Extrude = GeometryAction(
        "extrude",
        "Extrude edge",
        new Chord(K.U, KeyModifiers.Shift)
    );
    public readonly Shortcut Parallel = GeometryAction(
        "parallel",
        "Parallel way",
        new Chord(K.P, KeyModifiers.Shift)
    );
    public readonly Shortcut Angles = GeometryAction(
        "angles",
        "Toggle angle snapping",
        new Chord(K.A, KeyModifiers.Shift)
    );
    public readonly Shortcut Arc = GeometryAction("arc", "Circle arc", new Chord(K.C, KeyModifiers.Shift));
    public readonly Shortcut Distribute = GeometryAction(
        "distribute",
        "Distribute nodes",
        new Chord(K.B, KeyModifiers.Shift)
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
        Nudges = new Dictionary<Shortcut, Avalonia.Point>
        {
            [NudgeUp] = new(0, -1),
            [NudgeDown] = new(0, 1),
            [NudgeLeft] = new(-1, 0),
            [NudgeRight] = new(1, 0),
            [NudgeUpMore] = new(0, -10),
            [NudgeDownMore] = new(0, 10),
            [NudgeLeftMore] = new(-10, 0),
            [NudgeRightMore] = new(10, 0),
        };
        ScaleFactors = new Dictionary<Shortcut, double>
        {
            [Grow] = 1.01,
            [Shrink] = 1 / 1.01,
            [GrowMore] = 1.1,
            [ShrinkMore] = 1 / 1.1,
        };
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

    public readonly Shortcut Split = new(
        nameof(Split),
        "Geometry",
        "Split at vertices",
        ShortcutScope.Editing,
        [new(K.X)]
    );

    public readonly Shortcut Combine = new(
        nameof(Combine),
        "Geometry",
        "Combine",
        ShortcutScope.Editing,
        [new(K.C)]
    );

    public readonly Shortcut Disconnect = new(
        nameof(Disconnect),
        "Geometry",
        "Disconnect shared vertices",
        ShortcutScope.Editing,
        [new(K.D)]
    );

    public readonly Shortcut Extract = new(
        nameof(Extract),
        "Geometry",
        "Extract point",
        ShortcutScope.Editing,
        [new(K.E)]
    );

    public readonly Shortcut ExtractOnly = new(
        nameof(ExtractOnly),
        "Geometry",
        "Extract without relations",
        ShortcutScope.Editing,
        [new(K.E, KeyModifiers.Shift)]
    );

    public readonly Shortcut Reverse = new(
        nameof(Reverse),
        "Geometry",
        "Reverse direction",
        ShortcutScope.Editing,
        [new(K.V)]
    );

    public readonly Shortcut Square = new(
        nameof(Square),
        "Geometry",
        "Square corners",
        ShortcutScope.Editing,
        [new(K.Q)]
    );

    public readonly Shortcut Straighten = new(
        nameof(Straighten),
        "Geometry",
        "Straighten",
        ShortcutScope.Editing,
        [new(K.S)]
    );

    public readonly Shortcut Circularize = new(
        nameof(Circularize),
        "Geometry",
        "Circularize",
        ShortcutScope.Editing,
        [new(K.O)]
    );

    public readonly Shortcut ReflectLong = new(
        nameof(ReflectLong),
        "Geometry",
        "Flip along long axis",
        ShortcutScope.Editing,
        [new(K.T)]
    );

    public readonly Shortcut ReflectShort = new(
        nameof(ReflectShort),
        "Geometry",
        "Flip along short axis",
        ShortcutScope.Editing,
        [new(K.Y)]
    );

    public readonly Shortcut Move = new(
        nameof(Move),
        "Geometry",
        "Move selection",
        ShortcutScope.Editing,
        [new(K.M)]
    );

    public readonly Shortcut Rotate = new(
        nameof(Rotate),
        "Geometry",
        "Rotate selection",
        ShortcutScope.Editing,
        [new(K.R)]
    );

    public readonly Shortcut Copy = new(
        nameof(Copy),
        "Geometry",
        "Copy selection",
        ShortcutScope.Editing,
        [new(K.C, KeyModifiers.Control)]
    );

    public readonly Shortcut Paste = new(
        nameof(Paste),
        "Geometry",
        "Paste at pointer",
        ShortcutScope.Editing,
        [new(K.V, KeyModifiers.Control)]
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

    public readonly Shortcut NudgeUp = new(
        nameof(NudgeUp),
        "Transform",
        "Nudge Up",
        ShortcutScope.Editing,
        [new(K.Up)]
    );

    public readonly Shortcut NudgeDown = new(
        nameof(NudgeDown),
        "Transform",
        "Nudge Down",
        ShortcutScope.Editing,
        [new(K.Down)]
    );

    public readonly Shortcut NudgeLeft = new(
        nameof(NudgeLeft),
        "Transform",
        "Nudge Left",
        ShortcutScope.Editing,
        [new(K.Left)]
    );

    public readonly Shortcut NudgeRight = new(
        nameof(NudgeRight),
        "Transform",
        "Nudge Right",
        ShortcutScope.Editing,
        [new(K.Right)]
    );

    public readonly Shortcut Grow = new(
        nameof(Grow),
        "Transform",
        "Grow",
        ShortcutScope.Editing,
        [new(K.OemPlus, KeyModifiers.Shift), new(K.Add, KeyModifiers.Shift)]
    );

    public readonly Shortcut Shrink = new(
        nameof(Shrink),
        "Transform",
        "Shrink",
        ShortcutScope.Editing,
        [new(K.OemMinus, KeyModifiers.Shift), new(K.Subtract, KeyModifiers.Shift)]
    );

    public readonly Shortcut NudgeUpMore = new(
        nameof(NudgeUpMore),
        "Transform",
        "Nudge Up more",
        ShortcutScope.Editing,
        [new(K.Up, KeyModifiers.Alt)]
    );

    public readonly Shortcut NudgeDownMore = new(
        nameof(NudgeDownMore),
        "Transform",
        "Nudge Down more",
        ShortcutScope.Editing,
        [new(K.Down, KeyModifiers.Alt)]
    );

    public readonly Shortcut NudgeLeftMore = new(
        nameof(NudgeLeftMore),
        "Transform",
        "Nudge Left more",
        ShortcutScope.Editing,
        [new(K.Left, KeyModifiers.Alt)]
    );

    public readonly Shortcut NudgeRightMore = new(
        nameof(NudgeRightMore),
        "Transform",
        "Nudge Right more",
        ShortcutScope.Editing,
        [new(K.Right, KeyModifiers.Alt)]
    );

    public readonly Shortcut GrowMore = new(
        nameof(GrowMore),
        "Transform",
        "Grow more",
        ShortcutScope.Editing,
        [
            new(K.OemPlus, KeyModifiers.Alt | KeyModifiers.Shift),
            new(K.Add, KeyModifiers.Alt | KeyModifiers.Shift),
        ]
    );

    public readonly Shortcut ShrinkMore = new(
        nameof(ShrinkMore),
        "Transform",
        "Shrink more",
        ShortcutScope.Editing,
        [
            new(K.OemMinus, KeyModifiers.Alt | KeyModifiers.Shift),
            new(K.Subtract, KeyModifiers.Alt | KeyModifiers.Shift),
        ]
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
