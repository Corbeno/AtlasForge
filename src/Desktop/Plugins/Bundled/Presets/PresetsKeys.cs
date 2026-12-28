using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class PresetsKeys
{
    static readonly ShortcutScope Picker = ShortcutScope.Named("presets.picker", true);

    /// <summary>Open the preset picker for the selected feature.</summary>
    public readonly Shortcut Preset = new(
        nameof(Preset),
        "Editing",
        "Find or edit a preset",
        ShortcutScope.Editing,
        [new(K.P)]
    );

    public readonly Shortcut Find = new(
        nameof(Find),
        "Preset picker",
        "Focus preset search",
        Picker,
        [new(K.F, KeyModifiers.Control)]
    );

    public readonly Shortcut Accept = new(
        nameof(Accept),
        "Preset picker",
        "Apply preset",
        Picker,
        [new(K.Enter, KeyModifiers.Control)]
    );

    public readonly Shortcut Previous = new(
        nameof(Previous),
        "Preset picker",
        "Previous search result",
        Picker,
        [new(K.Up)]
    );

    public readonly Shortcut Next = new(
        nameof(Next),
        "Preset picker",
        "Next search result",
        Picker,
        [new(K.Down)]
    );

    /// <summary>Apply the highlighted preset or choose the first field option.</summary>
    public readonly Shortcut Choose = new(
        nameof(Choose),
        "Preset picker",
        "Choose preset or field option",
        Picker,
        [new(K.Enter)]
    );

    public readonly Shortcut ClosePicker = new(
        nameof(ClosePicker),
        "Preset picker",
        "Cancel preset",
        Picker,
        [new(K.Escape)]
    );
}
