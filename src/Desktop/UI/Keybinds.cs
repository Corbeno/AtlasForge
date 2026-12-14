using System.ComponentModel;
using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

[Flags]
internal enum ShortcutScope
{
    Editing = 1,
    Overview = 2,
    Tags = 4,
    Presets = 8,
    Settings = 16,
    Map = Editing | Overview,
    Editor = Map | Tags,
}

internal readonly record struct Chord(K Key, KeyModifiers Modifiers = KeyModifiers.None)
{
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

internal sealed class Shortcut(string id, string section, string name, ShortcutScope scope, Chord[] defaults)
    : INotifyPropertyChanged
{
    public string Id => id;
    public string Section => section;
    public string Name => name;
    public ShortcutScope Scope => scope;
    public IReadOnlyList<Chord> Defaults { get; } = defaults;
    public IReadOnlyList<Chord> Gestures { get; private set; } = defaults;
    public bool Modified => !Gestures.SequenceEqual(Defaults);

    public bool Matches(KeyEventArgs e) => Gestures.Contains(new Chord(e.Key, e.KeyModifiers));

    public string Keys => string.Join(" / ", Gestures);
    public string Tip => $"{Name}   {Keys}";
    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Set(IReadOnlyList<Chord> keys)
    {
        Gestures = keys;
        PropertyChanged?.Invoke(this, new(nameof(Tip)));
    }
}

internal static class Keybinds
{
    static readonly List<Shortcut> bindings = new();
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

    public static readonly Shortcut Open = Define(
        nameof(Open),
        "Files",
        "Open OSM XML",
        ShortcutScope.Editor,
        new Chord(K.O, KeyModifiers.Control)
    );
    public static readonly Shortcut Save = Define(
        nameof(Save),
        "Files",
        "Save as .osm",
        ShortcutScope.Editor,
        new Chord(K.S, KeyModifiers.Control)
    );
    public static readonly Shortcut Export = Define(
        nameof(Export),
        "Files",
        "Export .osc changes",
        ShortcutScope.Editor,
        new Chord(K.S, KeyModifiers.Control | KeyModifiers.Shift)
    );
    public static readonly Shortcut World = Define(
        nameof(World),
        "Map",
        "World map",
        ShortcutScope.Map,
        new Chord(K.G)
    );
    public static readonly Shortcut Fit = Define(
        nameof(Fit),
        "Map",
        "Fit loaded data",
        ShortcutScope.Map,
        new Chord(K.F)
    );
    public static readonly Shortcut ZoomIn = Define(
        nameof(ZoomIn),
        "Map",
        "Zoom in",
        ShortcutScope.Map,
        new Chord(K.OemPlus),
        new Chord(K.OemPlus, KeyModifiers.Shift),
        new Chord(K.Add)
    );
    public static readonly Shortcut ZoomOut = Define(
        nameof(ZoomOut),
        "Map",
        "Zoom out",
        ShortcutScope.Map,
        new Chord(K.OemMinus),
        new Chord(K.Subtract)
    );
    public static readonly Shortcut Help = Define(
        nameof(Help),
        "Map",
        "Show keybinds",
        ShortcutScope.Editor,
        new Chord(K.F1)
    );
    public static readonly Shortcut Select = Define(
        nameof(Select),
        "Editing",
        "Select or drag",
        ShortcutScope.Editing,
        new Chord(K.S)
    );
    public static readonly Shortcut Point = Define(
        nameof(Point),
        "Editing",
        "Add point",
        ShortcutScope.Editing,
        new Chord(K.N)
    );
    public static readonly Shortcut Way = Define(
        nameof(Way),
        "Editing",
        "Draw way",
        ShortcutScope.Editing,
        new Chord(K.W)
    );
    public static readonly Shortcut Area = Define(
        nameof(Area),
        "Editing",
        "Draw area",
        ShortcutScope.Editing,
        new Chord(K.A)
    );
    public static readonly Shortcut Preset = Define(
        nameof(Preset),
        "Editing",
        "Find or edit a preset",
        ShortcutScope.Editing,
        new Chord(K.P)
    );
    public static readonly Shortcut Undo = Define(
        nameof(Undo),
        "Editing",
        "Undo",
        ShortcutScope.Map,
        new Chord(K.Z, KeyModifiers.Control)
    );
    public static readonly Shortcut Redo = Define(
        nameof(Redo),
        "Editing",
        "Redo",
        ShortcutScope.Map,
        new Chord(K.Y, KeyModifiers.Control),
        new Chord(K.Z, KeyModifiers.Control | KeyModifiers.Shift)
    );
    public static readonly Shortcut Delete = Define(
        nameof(Delete),
        "Editing",
        "Delete selection",
        ShortcutScope.Editing,
        new Chord(K.Delete)
    );
    public static readonly Shortcut Cancel = Define(
        nameof(Cancel),
        "Editing",
        "Cancel drawing or deselect",
        ShortcutScope.Editing,
        new Chord(K.Escape)
    );
    public static readonly Shortcut Finish = Define(
        nameof(Finish),
        "Editing",
        "Finish drawing",
        ShortcutScope.Editing,
        new Chord(K.Enter)
    );
    public static readonly Shortcut RemoveLast = Define(
        nameof(RemoveLast),
        "Editing",
        "Remove last vertex",
        ShortcutScope.Editing,
        new Chord(K.Back)
    );
    public static readonly Shortcut EditCenter = Define(
        nameof(EditCenter),
        "Overview",
        "Edit at center",
        ShortcutScope.Overview,
        new Chord(K.Enter)
    );
    public static readonly Shortcut Return = Define(
        nameof(Return),
        "Overview",
        "Return to last view",
        ShortcutScope.Overview,
        new Chord(K.Escape)
    );
    public static readonly Shortcut TagEnter = Define(
        nameof(TagEnter),
        "Tag fields",
        "Move to value or apply tags",
        ShortcutScope.Tags,
        new Chord(K.Enter)
    );
    public static readonly Shortcut Discard = Define(
        nameof(Discard),
        "Tag fields",
        "Discard pending tag edits",
        ShortcutScope.Tags,
        new Chord(K.Escape)
    );
    public static readonly Shortcut Find = Define(
        nameof(Find),
        "Preset picker",
        "Focus preset search",
        ShortcutScope.Presets,
        new Chord(K.F, KeyModifiers.Control)
    );
    public static readonly Shortcut Accept = Define(
        nameof(Accept),
        "Preset picker",
        "Apply preset",
        ShortcutScope.Presets,
        new Chord(K.Enter, KeyModifiers.Control)
    );
    public static readonly Shortcut Previous = Define(
        nameof(Previous),
        "Preset picker",
        "Previous search result",
        ShortcutScope.Presets,
        new Chord(K.Up)
    );
    public static readonly Shortcut Next = Define(
        nameof(Next),
        "Preset picker",
        "Next search result",
        ShortcutScope.Presets,
        new Chord(K.Down)
    );
    public static readonly Shortcut Choose = Define(
        nameof(Choose),
        "Preset picker",
        "Focus form or choose first option",
        ShortcutScope.Presets,
        new Chord(K.Enter)
    );
    public static readonly Shortcut ClosePicker = Define(
        nameof(ClosePicker),
        "Preset picker",
        "Cancel preset",
        ShortcutScope.Presets,
        new Chord(K.Escape)
    );
    public static readonly Shortcut CloseSettings = Define(
        nameof(CloseSettings),
        "Settings",
        "Close settings",
        ShortcutScope.Settings,
        new Chord(K.Escape)
    );

    public static Shortcut ForTool(Tool tool) =>
        tool switch
        {
            Tool.Select => Select,
            Tool.Point => Point,
            Tool.Way => Way,
            Tool.Area => Area,
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };

    public const KeyModifiers PickWay = KeyModifiers.Alt;
    public const KeyModifiers BypassSnap = KeyModifiers.Shift;
    public const KeyModifiers JumpToEdit = KeyModifiers.Shift;
    public const KeyModifiers Align = KeyModifiers.Control;
}
