using System.ComponentModel;
using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

/// <summary>Where a shortcut applies. Combine scopes with the bitwise OR operator.</summary>
[Flags]
public enum ShortcutScope
{
    /// <summary>The map is in editing mode and a text box does not have focus.</summary>
    Editing = 1,

    /// <summary>The map shows the zoomed-out tile overview.</summary>
    Overview = 2,

    /// <summary>An editor text box has focus. Ordinary typing keys stay in the text box.</summary>
    Tags = 4,

    /// <summary>Used by the preset picker. The picker handles its own shortcuts.</summary>
    Presets = 8,

    /// <summary>Used by the settings dialog. The dialog handles its own shortcuts.</summary>
    Settings = 16,

    /// <summary>Both editing and overview modes, outside text boxes.</summary>
    Map = Editing | Overview,

    /// <summary>The main window, including text boxes. Excludes separate dialogs.</summary>
    Editor = Map | Tags,
}

/// <summary>One key combination, such as Ctrl+S.</summary>
/// <param name="Key">Avalonia key to press.</param>
/// <param name="Modifiers">Modifier keys to hold at the same time. Defaults to none.</param>
public readonly record struct Chord(K Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    /// <summary>True for a recognized key combination with a main key other than a modifier.</summary>
    public bool IsValid =>
        Enum.IsDefined(Key)
        && Key
            is not (
                K.None
                or K.LeftShift
                or K.RightShift
                or K.LeftCtrl
                or K.RightCtrl
                or K.LeftAlt
                or K.RightAlt
                or K.LWin
                or K.RWin
                or K.System
                or K.ImeProcessed
                or K.DeadCharProcessed
            )
        && (Modifiers & ~(KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta))
            == 0;

    /// <summary>True for keys normally used to type or erase text.</summary>
    public bool IsTypingKey =>
        (Modifiers & ~KeyModifiers.Shift) == 0
        && Key
            is >= K.A
                and <= K.Z
                or >= K.D0
                and <= K.D9
                or >= K.NumPad0
                and <= K.Divide
                or >= K.OemSemicolon
                and <= K.OemTilde
                or >= K.OemOpenBrackets
                and <= K.OemBackslash
                or K.Space
                or K.Back
                or K.Delete;

    /// <summary>Formats the combination for display, for example Ctrl+S.</summary>
    public override string ToString() =>
        (Modifiers.HasFlag(KeyModifiers.Meta) ? "Meta+" : "")
        + (Modifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "")
        + (Modifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "")
        + (Modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "")
        + (
            Key switch
            {
                K.OemOpenBrackets => "[",
                K.OemCloseBrackets => "]",
                K.OemPipe => "\\",
                K.OemPlus => "=",
                K.OemMinus => "−",
                K.Add => "Num +",
                K.Subtract => "Num −",
                K.Escape => "Esc",
                K.Back => "Backspace",
                K.Enter => "Enter",
                >= K.D0 and <= K.D9 => (Key - K.D0).ToString(),
                _ => Key.ToString(),
            }
        );
}

/// <summary>A named action and the key combinations that trigger it.</summary>
/// <param name="id">Stable command ID.</param>
/// <param name="section">Group name in the built-in keybind list.</param>
/// <param name="name">Label shown to the user.</param>
/// <param name="scope">Where this shortcut applies.</param>
/// <param name="defaults">Alternative key combinations. Any one of them can trigger the action.</param>
public sealed class Shortcut(string id, string section, string name, ShortcutScope scope, Chord[] defaults)
    : INotifyPropertyChanged
{
    /// <summary>Command ID used by PluginBuilder.Command when given this shortcut.</summary>
    public string Id => id;

    /// <summary>Group heading for this shortcut in the built-in list.</summary>
    public string Section => section;

    /// <summary>Action label shown in tooltips.</summary>
    public string Name => name;

    /// <summary>Where the shortcut can run.</summary>
    public ShortcutScope Scope => scope;

    /// <summary>Original key combinations, used when resetting a shortcut.</summary>
    public IReadOnlyList<Chord> Defaults { get; } = defaults;

    /// <summary>Current key combinations, including any changes made by the user.</summary>
    public IReadOnlyList<Chord> Gestures { get; private set; } = defaults;

    /// <summary>True when the current key combinations differ from the defaults.</summary>
    public bool Modified => !Gestures.SequenceEqual(Defaults);

    /// <summary>Checks the key and modifiers against the current combinations. Check the scope separately.</summary>
    /// <param name="e">Key press to test.</param>
    public bool Matches(KeyEventArgs e) => Gestures.Contains(new Chord(e.Key, e.KeyModifiers));

    /// <summary>Current combinations formatted for display and separated by slashes.</summary>
    public string Keys => string.Join(" / ", Gestures);

    /// <summary>Action name and current keys for a button tooltip.</summary>
    public string Tip => $"{Name}   {Keys}";

    /// <summary>Signals that Tip changed after a call to Set.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Replaces the current combinations in memory. This does not save them to disk.</summary>
    /// <param name="keys">New combinations. Pass Defaults to restore the original ones.</param>
    public void Set(IReadOnlyList<Chord> keys)
    {
        Gestures = keys;
        PropertyChanged?.Invoke(this, new(nameof(Tip)));
    }
}

/// <summary>Built-in shortcuts and mouse modifiers. Reuse a shortcut to respect the user’s key choices.</summary>
public static class Keybinds
{
    static readonly List<Shortcut> bindings = new();

    /// <summary>Built-in shortcuts, including those from disabled plugins. Custom plugin shortcuts are separate.</summary>
    public static IReadOnlyList<Shortcut> All => bindings;

    static Shortcut Define(
        string id,
        string section,
        string name,
        ShortcutScope scope,
        params Chord[] gestures
    )
    {
        var shortcut = new Shortcut(id, section, name, scope, gestures);
        bindings.Add(shortcut);
        return shortcut;
    }

    /// <summary>Open a local OSM file.</summary>
    public static readonly Shortcut Open = Define(
        nameof(Open),
        "Files",
        "Open OSM XML",
        ShortcutScope.Editor,
        new Chord(K.O, KeyModifiers.Control)
    );

    /// <summary>Save the map as an OSM file.</summary>
    public static readonly Shortcut Save = Define(
        nameof(Save),
        "Files",
        "Save as .osm",
        ShortcutScope.Editor,
        new Chord(K.S, KeyModifiers.Control)
    );

    /// <summary>Export changes as an OSC file.</summary>
    public static readonly Shortcut Export = Define(
        nameof(Export),
        "Files",
        "Export .osc changes",
        ShortcutScope.Editor,
        new Chord(K.S, KeyModifiers.Control | KeyModifiers.Shift)
    );

    /// <summary>Show the whole world.</summary>
    public static readonly Shortcut World = Define(
        nameof(World),
        "Map",
        "World map",
        ShortcutScope.Map,
        new Chord(K.G)
    );

    /// <summary>Zoom in one level at the center of the map.</summary>
    public static readonly Shortcut ZoomIn = Define(
        nameof(ZoomIn),
        "Map",
        "Zoom in",
        ShortcutScope.Map,
        new Chord(K.OemPlus),
        new Chord(K.Add)
    );

    /// <summary>Zoom out one level at the center of the map.</summary>
    public static readonly Shortcut ZoomOut = Define(
        nameof(ZoomOut),
        "Map",
        "Zoom out",
        ShortcutScope.Map,
        new Chord(K.OemMinus),
        new Chord(K.Subtract)
    );

    /// <summary>Pan left.</summary>
    public static readonly Shortcut PanLeft = Define(
        nameof(PanLeft),
        "Map",
        "Pan left",
        ShortcutScope.Map,
        new Chord(K.Left)
    );

    /// <summary>Pan left farther.</summary>
    public static readonly Shortcut PanLeftMore = Define(
        nameof(PanLeftMore),
        "Map",
        "Pan left farther",
        ShortcutScope.Map,
        new Chord(K.Left, KeyModifiers.Alt)
    );

    /// <summary>Pan right.</summary>
    public static readonly Shortcut PanRight = Define(
        nameof(PanRight),
        "Map",
        "Pan right",
        ShortcutScope.Map,
        new Chord(K.Right)
    );

    /// <summary>Pan right farther.</summary>
    public static readonly Shortcut PanRightMore = Define(
        nameof(PanRightMore),
        "Map",
        "Pan right farther",
        ShortcutScope.Map,
        new Chord(K.Right, KeyModifiers.Alt)
    );

    /// <summary>Pan up.</summary>
    public static readonly Shortcut PanUp = Define(
        nameof(PanUp),
        "Map",
        "Pan up",
        ShortcutScope.Map,
        new Chord(K.Up)
    );

    /// <summary>Pan up farther.</summary>
    public static readonly Shortcut PanUpMore = Define(
        nameof(PanUpMore),
        "Map",
        "Pan up farther",
        ShortcutScope.Map,
        new Chord(K.Up, KeyModifiers.Alt)
    );

    /// <summary>Pan down.</summary>
    public static readonly Shortcut PanDown = Define(
        nameof(PanDown),
        "Map",
        "Pan down",
        ShortcutScope.Map,
        new Chord(K.Down)
    );

    /// <summary>Pan down farther.</summary>
    public static readonly Shortcut PanDownMore = Define(
        nameof(PanDownMore),
        "Map",
        "Pan down farther",
        ShortcutScope.Map,
        new Chord(K.Down, KeyModifiers.Alt)
    );

    /// <summary>Zoom in two levels.</summary>
    public static readonly Shortcut ZoomInMore = Define(
        nameof(ZoomInMore),
        "Map",
        "Zoom in two levels",
        ShortcutScope.Map,
        new Chord(K.OemPlus, KeyModifiers.Alt),
        new Chord(K.Add, KeyModifiers.Alt)
    );

    /// <summary>Zoom out two levels.</summary>
    public static readonly Shortcut ZoomOutMore = Define(
        nameof(ZoomOutMore),
        "Map",
        "Zoom out two levels",
        ShortcutScope.Map,
        new Chord(K.OemMinus, KeyModifiers.Alt),
        new Chord(K.Subtract, KeyModifiers.Alt)
    );

    /// <summary>Switch to selection mode.</summary>
    public static readonly Shortcut Select = Define(
        nameof(Select),
        "Editing",
        "Select or drag",
        ShortcutScope.Editing,
        new Chord(K.D0)
    );

    /// <summary>Start placing a point.</summary>
    public static readonly Shortcut Point = Define(
        nameof(Point),
        "Editing",
        "Add point",
        ShortcutScope.Editing,
        new Chord(K.D1),
        new Chord(K.N)
    );

    /// <summary>Start drawing a path.</summary>
    public static readonly Shortcut Way = Define(
        nameof(Way),
        "Editing",
        "Draw way",
        ShortcutScope.Editing,
        new Chord(K.D2),
        new Chord(K.W)
    );

    /// <summary>Start drawing a closed area.</summary>
    public static readonly Shortcut Area = Define(
        nameof(Area),
        "Editing",
        "Draw area",
        ShortcutScope.Editing,
        new Chord(K.D3)
    );

    /// <summary>Open the preset picker for the selected feature.</summary>
    public static readonly Shortcut Preset = Define(
        nameof(Preset),
        "Editing",
        "Find or edit a preset",
        ShortcutScope.Editing,
        new Chord(K.P)
    );

    /// <summary>Remove the last draft node or undo the last edit.</summary>
    public static readonly Shortcut Undo = Define(
        nameof(Undo),
        "Editing",
        "Undo",
        ShortcutScope.Map,
        new Chord(K.Z, KeyModifiers.Control)
    );

    /// <summary>Redo an edit when no drawing is in progress.</summary>
    public static readonly Shortcut Redo = Define(
        nameof(Redo),
        "Editing",
        "Redo",
        ShortcutScope.Map,
        new Chord(K.Y, KeyModifiers.Control),
        new Chord(K.Z, KeyModifiers.Control | KeyModifiers.Shift)
    );

    /// <summary>Delete selected features and all vertices used only by the deleted ways.</summary>
    public static readonly Shortcut Delete = Define(
        nameof(Delete),
        "Editing",
        "Delete selection",
        ShortcutScope.Editing,
        new Chord(K.Delete),
        new Chord(K.Back, KeyModifiers.Control)
    );

    /// <summary>Cancel the current drawing or clear the selection.</summary>
    public static readonly Shortcut Cancel = Define(
        nameof(Cancel),
        "Editing",
        "Cancel drawing or deselect",
        ShortcutScope.Editing,
        new Chord(K.Escape)
    );

    /// <summary>Complete the current way or area.</summary>
    public static readonly Shortcut Finish = Define(
        nameof(Finish),
        "Editing",
        "Finish drawing",
        ShortcutScope.Editing,
        new Chord(K.Enter)
    );

    /// <summary>Remove the last node of the unfinished drawing.</summary>
    public static readonly Shortcut RemoveLast = Define(
        nameof(RemoveLast),
        "Editing",
        "Remove last vertex",
        ShortcutScope.Editing,
        new Chord(K.Back)
    );

    /// <summary>Open the selected feature's action menu.</summary>
    public static readonly Shortcut FeatureMenu = Define(
        nameof(FeatureMenu),
        "Selection",
        "Feature menu",
        ShortcutScope.Editing,
        new Chord(K.Apps),
        new Chord(K.F10, KeyModifiers.Shift)
    );

    /// <summary>Select or place at pointer.</summary>
    public static readonly Shortcut Place = Define(
        nameof(Place),
        "Geometry",
        "Select or place at pointer",
        ShortcutScope.Editing,
        new Chord(K.Space)
    );

    /// <summary>Continue line.</summary>
    public static readonly Shortcut Continue = Define(
        nameof(Continue),
        "Geometry",
        "Continue line",
        ShortcutScope.Editing,
        new Chord(K.A)
    );

    /// <summary>Follow adjacent way.</summary>
    public static readonly Shortcut Follow = Define(
        nameof(Follow),
        "Geometry",
        "Follow adjacent way",
        ShortcutScope.Editing,
        new Chord(K.F)
    );

    /// <summary>Split at vertices.</summary>
    public static readonly Shortcut Split = Define(
        nameof(Split),
        "Geometry",
        "Split at vertices",
        ShortcutScope.Editing,
        new Chord(K.X)
    );

    /// <summary>Combine features.</summary>
    public static readonly Shortcut Combine = Define(
        nameof(Combine),
        "Geometry",
        "Combine features",
        ShortcutScope.Editing,
        new Chord(K.C)
    );

    /// <summary>Disconnect shared vertices.</summary>
    public static readonly Shortcut Disconnect = Define(
        nameof(Disconnect),
        "Geometry",
        "Disconnect shared vertices",
        ShortcutScope.Editing,
        new Chord(K.D)
    );

    /// <summary>Extract point.</summary>
    public static readonly Shortcut Extract = Define(
        nameof(Extract),
        "Geometry",
        "Extract point",
        ShortcutScope.Editing,
        new Chord(K.E)
    );

    /// <summary>Extract without relations.</summary>
    public static readonly Shortcut ExtractOnly = Define(
        nameof(ExtractOnly),
        "Geometry",
        "Extract without relations",
        ShortcutScope.Editing,
        new Chord(K.E, KeyModifiers.Shift)
    );

    /// <summary>Reverse direction.</summary>
    public static readonly Shortcut Reverse = Define(
        nameof(Reverse),
        "Geometry",
        "Reverse direction",
        ShortcutScope.Editing,
        new Chord(K.V)
    );

    /// <summary>Square corners.</summary>
    public static readonly Shortcut Square = Define(
        nameof(Square),
        "Geometry",
        "Square corners",
        ShortcutScope.Editing,
        new Chord(K.Q)
    );

    /// <summary>Straighten.</summary>
    public static readonly Shortcut Straighten = Define(
        nameof(Straighten),
        "Geometry",
        "Straighten",
        ShortcutScope.Editing,
        new Chord(K.S)
    );

    /// <summary>Circularize.</summary>
    public static readonly Shortcut Circularize = Define(
        nameof(Circularize),
        "Geometry",
        "Circularize",
        ShortcutScope.Editing,
        new Chord(K.O)
    );

    /// <summary>Flip along long axis.</summary>
    public static readonly Shortcut ReflectLong = Define(
        nameof(ReflectLong),
        "Geometry",
        "Flip along long axis",
        ShortcutScope.Editing,
        new Chord(K.T)
    );

    /// <summary>Flip along short axis.</summary>
    public static readonly Shortcut ReflectShort = Define(
        nameof(ReflectShort),
        "Geometry",
        "Flip along short axis",
        ShortcutScope.Editing,
        new Chord(K.Y)
    );

    /// <summary>Move selection.</summary>
    public static readonly Shortcut Move = Define(
        nameof(Move),
        "Geometry",
        "Move selection",
        ShortcutScope.Editing,
        new Chord(K.M)
    );

    /// <summary>Rotate selection.</summary>
    public static readonly Shortcut Rotate = Define(
        nameof(Rotate),
        "Geometry",
        "Rotate selection",
        ShortcutScope.Editing,
        new Chord(K.R)
    );

    /// <summary>Copy selection.</summary>
    public static readonly Shortcut Copy = Define(
        nameof(Copy),
        "Geometry",
        "Copy selection",
        ShortcutScope.Editing,
        new Chord(K.C, KeyModifiers.Control)
    );

    /// <summary>Paste at pointer.</summary>
    public static readonly Shortcut Paste = Define(
        nameof(Paste),
        "Geometry",
        "Paste at pointer",
        ShortcutScope.Editing,
        new Chord(K.V, KeyModifiers.Control)
    );

    /// <summary>Zoom to selection.</summary>
    public static readonly Shortcut ZoomSelection = Define(
        nameof(ZoomSelection),
        "Selection",
        "Zoom to selection",
        ShortcutScope.Editing,
        new Chord(K.Z)
    );

    /// <summary>Select parent way.</summary>
    public static readonly Shortcut Parent = Define(
        nameof(Parent),
        "Selection",
        "Select parent way",
        ShortcutScope.Editing,
        new Chord(K.Up, KeyModifiers.Control)
    );

    /// <summary>Select child node.</summary>
    public static readonly Shortcut Child = Define(
        nameof(Child),
        "Selection",
        "Select child node",
        ShortcutScope.Editing,
        new Chord(K.Down, KeyModifiers.Control)
    );

    /// <summary>Cycle parent way.</summary>
    public static readonly Shortcut CycleParent = Define(
        nameof(CycleParent),
        "Selection",
        "Cycle parent way",
        ShortcutScope.Editing,
        new Chord(K.OemPipe),
        new Chord(K.Pause)
    );

    /// <summary>Previous vertex.</summary>
    public static readonly Shortcut PreviousVertex = Define(
        nameof(PreviousVertex),
        "Selection",
        "Previous vertex",
        ShortcutScope.Editing,
        new Chord(K.OemOpenBrackets),
        new Chord(K.Home)
    );

    /// <summary>Next vertex.</summary>
    public static readonly Shortcut NextVertex = Define(
        nameof(NextVertex),
        "Selection",
        "Next vertex",
        ShortcutScope.Editing,
        new Chord(K.OemCloseBrackets),
        new Chord(K.End)
    );

    /// <summary>First vertex.</summary>
    public static readonly Shortcut FirstVertex = Define(
        nameof(FirstVertex),
        "Selection",
        "First vertex",
        ShortcutScope.Editing,
        new Chord(K.OemOpenBrackets, KeyModifiers.Shift),
        new Chord(K.PageUp)
    );

    /// <summary>Last vertex.</summary>
    public static readonly Shortcut LastVertex = Define(
        nameof(LastVertex),
        "Selection",
        "Last vertex",
        ShortcutScope.Editing,
        new Chord(K.OemCloseBrackets, KeyModifiers.Shift),
        new Chord(K.PageDown)
    );

    /// <summary>Nudge Up.</summary>
    public static readonly Shortcut NudgeUp = Define(
        nameof(NudgeUp),
        "Transform",
        "Nudge Up",
        ShortcutScope.Editing,
        new Chord(K.Up, KeyModifiers.Shift)
    );

    /// <summary>Nudge Down.</summary>
    public static readonly Shortcut NudgeDown = Define(
        nameof(NudgeDown),
        "Transform",
        "Nudge Down",
        ShortcutScope.Editing,
        new Chord(K.Down, KeyModifiers.Shift)
    );

    /// <summary>Nudge Left.</summary>
    public static readonly Shortcut NudgeLeft = Define(
        nameof(NudgeLeft),
        "Transform",
        "Nudge Left",
        ShortcutScope.Editing,
        new Chord(K.Left, KeyModifiers.Shift)
    );

    /// <summary>Nudge Right.</summary>
    public static readonly Shortcut NudgeRight = Define(
        nameof(NudgeRight),
        "Transform",
        "Nudge Right",
        ShortcutScope.Editing,
        new Chord(K.Right, KeyModifiers.Shift)
    );

    /// <summary>Grow.</summary>
    public static readonly Shortcut Grow = Define(
        nameof(Grow),
        "Transform",
        "Grow",
        ShortcutScope.Editing,
        new Chord(K.OemPlus, KeyModifiers.Shift),
        new Chord(K.Add, KeyModifiers.Shift)
    );

    /// <summary>Shrink.</summary>
    public static readonly Shortcut Shrink = Define(
        nameof(Shrink),
        "Transform",
        "Shrink",
        ShortcutScope.Editing,
        new Chord(K.OemMinus, KeyModifiers.Shift),
        new Chord(K.Subtract, KeyModifiers.Shift)
    );

    /// <summary>Nudge Up more.</summary>
    public static readonly Shortcut NudgeUpMore = Define(
        nameof(NudgeUpMore),
        "Transform",
        "Nudge Up more",
        ShortcutScope.Editing,
        new Chord(K.Up, KeyModifiers.Alt | KeyModifiers.Shift)
    );

    /// <summary>Nudge Down more.</summary>
    public static readonly Shortcut NudgeDownMore = Define(
        nameof(NudgeDownMore),
        "Transform",
        "Nudge Down more",
        ShortcutScope.Editing,
        new Chord(K.Down, KeyModifiers.Alt | KeyModifiers.Shift)
    );

    /// <summary>Nudge Left more.</summary>
    public static readonly Shortcut NudgeLeftMore = Define(
        nameof(NudgeLeftMore),
        "Transform",
        "Nudge Left more",
        ShortcutScope.Editing,
        new Chord(K.Left, KeyModifiers.Alt | KeyModifiers.Shift)
    );

    /// <summary>Nudge Right more.</summary>
    public static readonly Shortcut NudgeRightMore = Define(
        nameof(NudgeRightMore),
        "Transform",
        "Nudge Right more",
        ShortcutScope.Editing,
        new Chord(K.Right, KeyModifiers.Alt | KeyModifiers.Shift)
    );

    /// <summary>Grow more.</summary>
    public static readonly Shortcut GrowMore = Define(
        nameof(GrowMore),
        "Transform",
        "Grow more",
        ShortcutScope.Editing,
        new Chord(K.OemPlus, KeyModifiers.Alt | KeyModifiers.Shift),
        new Chord(K.Add, KeyModifiers.Alt | KeyModifiers.Shift)
    );

    /// <summary>Shrink more.</summary>
    public static readonly Shortcut ShrinkMore = Define(
        nameof(ShrinkMore),
        "Transform",
        "Shrink more",
        ShortcutScope.Editing,
        new Chord(K.OemMinus, KeyModifiers.Alt | KeyModifiers.Shift),
        new Chord(K.Subtract, KeyModifiers.Alt | KeyModifiers.Shift)
    );

    /// <summary>Apply changes from a tag field.</summary>
    public static readonly Shortcut TagEnter = Define(
        nameof(TagEnter),
        "Tag fields",
        "Apply tags from a field",
        ShortcutScope.Tags,
        new Chord(K.Enter)
    );

    /// <summary>Discard pending tag changes and focus the map.</summary>
    public static readonly Shortcut Discard = Define(
        nameof(Discard),
        "Tag fields",
        "Discard pending tag edits",
        ShortcutScope.Tags,
        new Chord(K.Escape)
    );

    /// <summary>Focus the preset search box.</summary>
    public static readonly Shortcut Find = Define(
        nameof(Find),
        "Preset picker",
        "Focus preset search",
        ShortcutScope.Presets,
        new Chord(K.F, KeyModifiers.Control)
    );

    /// <summary>Apply the chosen preset.</summary>
    public static readonly Shortcut Accept = Define(
        nameof(Accept),
        "Preset picker",
        "Apply preset",
        ShortcutScope.Presets,
        new Chord(K.Enter, KeyModifiers.Control)
    );

    /// <summary>Select the previous preset search result.</summary>
    public static readonly Shortcut Previous = Define(
        nameof(Previous),
        "Preset picker",
        "Previous search result",
        ShortcutScope.Presets,
        new Chord(K.Up)
    );

    /// <summary>Select the next preset search result.</summary>
    public static readonly Shortcut Next = Define(
        nameof(Next),
        "Preset picker",
        "Next search result",
        ShortcutScope.Presets,
        new Chord(K.Down)
    );

    /// <summary>Move to the preset form or choose the first option.</summary>
    public static readonly Shortcut Choose = Define(
        nameof(Choose),
        "Preset picker",
        "Focus form or choose first option",
        ShortcutScope.Presets,
        new Chord(K.Enter)
    );

    /// <summary>Close the preset picker without applying a preset.</summary>
    public static readonly Shortcut ClosePicker = Define(
        nameof(ClosePicker),
        "Preset picker",
        "Cancel preset",
        ShortcutScope.Presets,
        new Chord(K.Escape)
    );

    /// <summary>Close the settings dialog.</summary>
    public static readonly Shortcut CloseSettings = Define(
        nameof(CloseSettings),
        "Settings",
        "Close settings",
        ShortcutScope.Settings,
        new Chord(K.Escape)
    );

    /// <summary>Gets the built-in shortcut that activates a map tool.</summary>
    /// <param name="tool">Tool to look up.</param>
    public static Shortcut ForTool(Tool tool) =>
        tool switch
        {
            Tool.Select => Select,
            Tool.Point => Point,
            Tool.Way => Way,
            Tool.Area => Area,
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };

    /// <summary>Hold while clicking to pick a way through a node.</summary>
    public const KeyModifiers PickWay = KeyModifiers.Alt;

    /// <summary>Hold while drawing to skip snapping to nearby nodes.</summary>
    public const KeyModifiers BypassSnap = KeyModifiers.Alt;

    /// <summary>Hold while double-clicking the overview to edit at the pointer.</summary>
    public const KeyModifiers JumpToEdit = KeyModifiers.Shift;

    /// <summary>Hold while dragging to move satellite imagery.</summary>
    public const KeyModifiers Align = KeyModifiers.Control;
}
