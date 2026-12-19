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
/// <param name="section">Group name in the Keybinds page.</param>
/// <param name="name">Label shown to the user.</param>
/// <param name="scope">Where this shortcut applies.</param>
/// <param name="defaults">Alternative key combinations. Any one of them can trigger the action.</param>
public sealed class Shortcut(string id, string section, string name, ShortcutScope scope, Chord[] defaults)
    : INotifyPropertyChanged
{
    /// <summary>Command ID used by PluginBuilder.Command when given this shortcut.</summary>
    public string Id => id;

    /// <summary>Group heading for this shortcut in the Keybinds page.</summary>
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
