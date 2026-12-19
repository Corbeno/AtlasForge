using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class PresetsKeys
{
    /// <summary>Open the preset picker for the selected feature.</summary>
    public readonly Shortcut Preset = new(
        nameof(Preset),
        "Editing",
        "Find or edit a preset",
        ShortcutScope.Editing,
        [new(K.P)]
    );

    /// <summary>Focus the preset search box.</summary>
    public readonly Shortcut Find = new(
        nameof(Find),
        "Preset picker",
        "Focus preset search",
        ShortcutScope.Presets,
        [new(K.F, KeyModifiers.Control)]
    );

    /// <summary>Apply the chosen preset.</summary>
    public readonly Shortcut Accept = new(
        nameof(Accept),
        "Preset picker",
        "Apply preset",
        ShortcutScope.Presets,
        [new(K.Enter, KeyModifiers.Control)]
    );

    /// <summary>Select the previous preset search result.</summary>
    public readonly Shortcut Previous = new(
        nameof(Previous),
        "Preset picker",
        "Previous search result",
        ShortcutScope.Presets,
        [new(K.Up)]
    );

    /// <summary>Select the next preset search result.</summary>
    public readonly Shortcut Next = new(
        nameof(Next),
        "Preset picker",
        "Next search result",
        ShortcutScope.Presets,
        [new(K.Down)]
    );

    /// <summary>Move to the preset form or choose the first option.</summary>
    public readonly Shortcut Choose = new(
        nameof(Choose),
        "Preset picker",
        "Focus form or choose first option",
        ShortcutScope.Presets,
        [new(K.Enter)]
    );

    /// <summary>Close the preset picker without applying a preset.</summary>
    public readonly Shortcut ClosePicker = new(
        nameof(ClosePicker),
        "Preset picker",
        "Cancel preset",
        ShortcutScope.Presets,
        [new(K.Escape)]
    );
}
