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

    /// <summary>Zoom to fit all loaded features.</summary>
    public static readonly Shortcut Fit = Define(
        nameof(Fit),
        "Map",
        "Fit loaded data",
        ShortcutScope.Map,
        new Chord(K.F)
    );

    /// <summary>Zoom in one level at the center of the map.</summary>
    public static readonly Shortcut ZoomIn = Define(
        nameof(ZoomIn),
        "Map",
        "Zoom in",
        ShortcutScope.Map,
        new Chord(K.OemPlus),
        new Chord(K.OemPlus, KeyModifiers.Shift),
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

    /// <summary>Open Settings on the Keybinds page.</summary>
    public static readonly Shortcut Help = Define(
        nameof(Help),
        "Map",
        "Show keybinds",
        ShortcutScope.Editor,
        new Chord(K.F1)
    );

    /// <summary>Switch to selection mode.</summary>
    public static readonly Shortcut Select = Define(
        nameof(Select),
        "Editing",
        "Select or drag",
        ShortcutScope.Editing,
        new Chord(K.S)
    );

    /// <summary>Start placing a point.</summary>
    public static readonly Shortcut Point = Define(
        nameof(Point),
        "Editing",
        "Add point",
        ShortcutScope.Editing,
        new Chord(K.N)
    );

    /// <summary>Start drawing a path.</summary>
    public static readonly Shortcut Way = Define(
        nameof(Way),
        "Editing",
        "Draw way",
        ShortcutScope.Editing,
        new Chord(K.W)
    );

    /// <summary>Start drawing a closed area.</summary>
    public static readonly Shortcut Area = Define(
        nameof(Area),
        "Editing",
        "Draw area",
        ShortcutScope.Editing,
        new Chord(K.A)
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

    /// <summary>Delete the selected feature if nothing references it.</summary>
    public static readonly Shortcut Delete = Define(
        nameof(Delete),
        "Editing",
        "Delete selection",
        ShortcutScope.Editing,
        new Chord(K.Delete)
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

    /// <summary>Enter editing mode at the center of the overview.</summary>
    public static readonly Shortcut EditCenter = Define(
        nameof(EditCenter),
        "Overview",
        "Edit at center",
        ShortcutScope.Overview,
        new Chord(K.Enter)
    );

    /// <summary>Return to the last editing view from the overview.</summary>
    public static readonly Shortcut Return = Define(
        nameof(Return),
        "Overview",
        "Return to last view",
        ShortcutScope.Overview,
        new Chord(K.Escape)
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
    public const KeyModifiers BypassSnap = KeyModifiers.Shift;

    /// <summary>Hold while double-clicking the overview to edit at the pointer.</summary>
    public const KeyModifiers JumpToEdit = KeyModifiers.Shift;

    /// <summary>Hold while dragging to move satellite imagery.</summary>
    public const KeyModifiers Align = KeyModifiers.Control;
}
