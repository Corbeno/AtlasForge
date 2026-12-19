using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class FilesKeys
{
    /// <summary>Open a local OSM file.</summary>
    public readonly Shortcut Open = new(
        nameof(Open),
        "Files",
        "Open OSM XML",
        ShortcutScope.Editor,
        [new(K.O, KeyModifiers.Control)]
    );

    /// <summary>Save the map as an OSM file.</summary>
    public readonly Shortcut Save = new(
        nameof(Save),
        "Files",
        "Save as .osm",
        ShortcutScope.Editor,
        [new(K.S, KeyModifiers.Control)]
    );

    /// <summary>Export changes as an OSC file.</summary>
    public readonly Shortcut Export = new(
        nameof(Export),
        "Files",
        "Export .osc changes",
        ShortcutScope.Editor,
        [new(K.S, KeyModifiers.Control | KeyModifiers.Shift)]
    );
}
