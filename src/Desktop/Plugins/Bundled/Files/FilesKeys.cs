using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class FilesKeys
{
    public readonly Shortcut Download = new(
        "files.download",
        "Files",
        "Download area",
        ShortcutScope.Map,
        [new(K.D, KeyModifiers.Control)]
    );

    public readonly Shortcut Clear = new(
        "files.clear",
        "Files",
        "Clear map data",
        ShortcutScope.Map,
        [new(K.X, KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt)]
    );

    public readonly Shortcut Open = new(
        nameof(Open),
        "Files",
        "Open OSM XML",
        ShortcutScope.Editor,
        [new(K.O, KeyModifiers.Control)]
    );

    public readonly Shortcut Save = new(
        nameof(Save),
        "Files",
        "Save as .osm",
        ShortcutScope.Editor,
        [new(K.S, KeyModifiers.Control)]
    );

    public readonly Shortcut Export = new(
        nameof(Export),
        "Files",
        "Export .osc changes",
        ShortcutScope.Editor,
        [new(K.S, KeyModifiers.Control | KeyModifiers.Shift)]
    );
}
