using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class EditingKeys
{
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

    /// <summary>Select or place at pointer.</summary>
    public readonly Shortcut Place = new(
        nameof(Place),
        "Geometry",
        "Select or place at pointer",
        ShortcutScope.Editing,
        [new(K.Space)]
    );

    /// <summary>Continue line.</summary>
    public readonly Shortcut Continue = new(
        nameof(Continue),
        "Geometry",
        "Continue line",
        ShortcutScope.Editing,
        [new(K.A)]
    );

    /// <summary>Follow adjacent way.</summary>
    public readonly Shortcut Follow = new(
        nameof(Follow),
        "Geometry",
        "Follow adjacent way",
        ShortcutScope.Editing,
        [new(K.F)]
    );

    /// <summary>Split at vertices.</summary>
    public readonly Shortcut Split = new(
        nameof(Split),
        "Geometry",
        "Split at vertices",
        ShortcutScope.Editing,
        [new(K.X)]
    );

    /// <summary>Combine features.</summary>
    public readonly Shortcut Combine = new(
        nameof(Combine),
        "Geometry",
        "Combine features",
        ShortcutScope.Editing,
        [new(K.C)]
    );

    /// <summary>Disconnect shared vertices.</summary>
    public readonly Shortcut Disconnect = new(
        nameof(Disconnect),
        "Geometry",
        "Disconnect shared vertices",
        ShortcutScope.Editing,
        [new(K.D)]
    );

    /// <summary>Extract point.</summary>
    public readonly Shortcut Extract = new(
        nameof(Extract),
        "Geometry",
        "Extract point",
        ShortcutScope.Editing,
        [new(K.E)]
    );

    /// <summary>Extract without relations.</summary>
    public readonly Shortcut ExtractOnly = new(
        nameof(ExtractOnly),
        "Geometry",
        "Extract without relations",
        ShortcutScope.Editing,
        [new(K.E, KeyModifiers.Shift)]
    );

    /// <summary>Reverse direction.</summary>
    public readonly Shortcut Reverse = new(
        nameof(Reverse),
        "Geometry",
        "Reverse direction",
        ShortcutScope.Editing,
        [new(K.V)]
    );

    /// <summary>Square corners.</summary>
    public readonly Shortcut Square = new(
        nameof(Square),
        "Geometry",
        "Square corners",
        ShortcutScope.Editing,
        [new(K.Q)]
    );

    /// <summary>Straighten.</summary>
    public readonly Shortcut Straighten = new(
        nameof(Straighten),
        "Geometry",
        "Straighten",
        ShortcutScope.Editing,
        [new(K.S)]
    );

    /// <summary>Circularize.</summary>
    public readonly Shortcut Circularize = new(
        nameof(Circularize),
        "Geometry",
        "Circularize",
        ShortcutScope.Editing,
        [new(K.O)]
    );

    /// <summary>Flip along long axis.</summary>
    public readonly Shortcut ReflectLong = new(
        nameof(ReflectLong),
        "Geometry",
        "Flip along long axis",
        ShortcutScope.Editing,
        [new(K.T)]
    );

    /// <summary>Flip along short axis.</summary>
    public readonly Shortcut ReflectShort = new(
        nameof(ReflectShort),
        "Geometry",
        "Flip along short axis",
        ShortcutScope.Editing,
        [new(K.Y)]
    );

    /// <summary>Move selection.</summary>
    public readonly Shortcut Move = new(
        nameof(Move),
        "Geometry",
        "Move selection",
        ShortcutScope.Editing,
        [new(K.M)]
    );

    /// <summary>Rotate selection.</summary>
    public readonly Shortcut Rotate = new(
        nameof(Rotate),
        "Geometry",
        "Rotate selection",
        ShortcutScope.Editing,
        [new(K.R)]
    );

    /// <summary>Copy selection.</summary>
    public readonly Shortcut Copy = new(
        nameof(Copy),
        "Geometry",
        "Copy selection",
        ShortcutScope.Editing,
        [new(K.C, KeyModifiers.Control)]
    );

    /// <summary>Paste at pointer.</summary>
    public readonly Shortcut Paste = new(
        nameof(Paste),
        "Geometry",
        "Paste at pointer",
        ShortcutScope.Editing,
        [new(K.V, KeyModifiers.Control)]
    );

    /// <summary>Zoom to selection.</summary>
    public readonly Shortcut ZoomSelection = new(
        nameof(ZoomSelection),
        "Selection",
        "Zoom to selection",
        ShortcutScope.Editing,
        [new(K.Z)]
    );

    /// <summary>Select parent way.</summary>
    public readonly Shortcut Parent = new(
        nameof(Parent),
        "Selection",
        "Select parent way",
        ShortcutScope.Editing,
        [new(K.Up, KeyModifiers.Control)]
    );

    /// <summary>Select child node.</summary>
    public readonly Shortcut Child = new(
        nameof(Child),
        "Selection",
        "Select child node",
        ShortcutScope.Editing,
        [new(K.Down, KeyModifiers.Control)]
    );

    /// <summary>Cycle parent way.</summary>
    public readonly Shortcut CycleParent = new(
        nameof(CycleParent),
        "Selection",
        "Cycle parent way",
        ShortcutScope.Editing,
        [new(K.OemPipe), new(K.Pause)]
    );

    /// <summary>Previous vertex.</summary>
    public readonly Shortcut PreviousVertex = new(
        nameof(PreviousVertex),
        "Selection",
        "Previous vertex",
        ShortcutScope.Editing,
        [new(K.OemOpenBrackets), new(K.Home)]
    );

    /// <summary>Next vertex.</summary>
    public readonly Shortcut NextVertex = new(
        nameof(NextVertex),
        "Selection",
        "Next vertex",
        ShortcutScope.Editing,
        [new(K.OemCloseBrackets), new(K.End)]
    );

    /// <summary>First vertex.</summary>
    public readonly Shortcut FirstVertex = new(
        nameof(FirstVertex),
        "Selection",
        "First vertex",
        ShortcutScope.Editing,
        [new(K.OemOpenBrackets, KeyModifiers.Shift), new(K.PageUp)]
    );

    /// <summary>Last vertex.</summary>
    public readonly Shortcut LastVertex = new(
        nameof(LastVertex),
        "Selection",
        "Last vertex",
        ShortcutScope.Editing,
        [new(K.OemCloseBrackets, KeyModifiers.Shift), new(K.PageDown)]
    );

    /// <summary>Nudge Up.</summary>
    public readonly Shortcut NudgeUp = new(
        nameof(NudgeUp),
        "Transform",
        "Nudge Up",
        ShortcutScope.Editing,
        [new(K.Up, KeyModifiers.Shift)]
    );

    /// <summary>Nudge Down.</summary>
    public readonly Shortcut NudgeDown = new(
        nameof(NudgeDown),
        "Transform",
        "Nudge Down",
        ShortcutScope.Editing,
        [new(K.Down, KeyModifiers.Shift)]
    );

    /// <summary>Nudge Left.</summary>
    public readonly Shortcut NudgeLeft = new(
        nameof(NudgeLeft),
        "Transform",
        "Nudge Left",
        ShortcutScope.Editing,
        [new(K.Left, KeyModifiers.Shift)]
    );

    /// <summary>Nudge Right.</summary>
    public readonly Shortcut NudgeRight = new(
        nameof(NudgeRight),
        "Transform",
        "Nudge Right",
        ShortcutScope.Editing,
        [new(K.Right, KeyModifiers.Shift)]
    );

    /// <summary>Grow.</summary>
    public readonly Shortcut Grow = new(
        nameof(Grow),
        "Transform",
        "Grow",
        ShortcutScope.Editing,
        [new(K.OemPlus, KeyModifiers.Shift), new(K.Add, KeyModifiers.Shift)]
    );

    /// <summary>Shrink.</summary>
    public readonly Shortcut Shrink = new(
        nameof(Shrink),
        "Transform",
        "Shrink",
        ShortcutScope.Editing,
        [new(K.OemMinus, KeyModifiers.Shift), new(K.Subtract, KeyModifiers.Shift)]
    );

    /// <summary>Nudge Up more.</summary>
    public readonly Shortcut NudgeUpMore = new(
        nameof(NudgeUpMore),
        "Transform",
        "Nudge Up more",
        ShortcutScope.Editing,
        [new(K.Up, KeyModifiers.Alt | KeyModifiers.Shift)]
    );

    /// <summary>Nudge Down more.</summary>
    public readonly Shortcut NudgeDownMore = new(
        nameof(NudgeDownMore),
        "Transform",
        "Nudge Down more",
        ShortcutScope.Editing,
        [new(K.Down, KeyModifiers.Alt | KeyModifiers.Shift)]
    );

    /// <summary>Nudge Left more.</summary>
    public readonly Shortcut NudgeLeftMore = new(
        nameof(NudgeLeftMore),
        "Transform",
        "Nudge Left more",
        ShortcutScope.Editing,
        [new(K.Left, KeyModifiers.Alt | KeyModifiers.Shift)]
    );

    /// <summary>Nudge Right more.</summary>
    public readonly Shortcut NudgeRightMore = new(
        nameof(NudgeRightMore),
        "Transform",
        "Nudge Right more",
        ShortcutScope.Editing,
        [new(K.Right, KeyModifiers.Alt | KeyModifiers.Shift)]
    );

    /// <summary>Grow more.</summary>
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

    /// <summary>Shrink more.</summary>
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
