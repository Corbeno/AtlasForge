using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class NavigationKeys
{
    /// <summary>Show the whole world.</summary>
    public readonly Shortcut World = new(nameof(World), "Map", "World map", ShortcutScope.Map, [new(K.G)]);

    /// <summary>Zoom in one level at the center of the map.</summary>
    public readonly Shortcut ZoomIn = new(
        nameof(ZoomIn),
        "Map",
        "Zoom in",
        ShortcutScope.Map,
        [new(K.OemPlus), new(K.Add)]
    );

    /// <summary>Zoom out one level at the center of the map.</summary>
    public readonly Shortcut ZoomOut = new(
        nameof(ZoomOut),
        "Map",
        "Zoom out",
        ShortcutScope.Map,
        [new(K.OemMinus), new(K.Subtract)]
    );

    /// <summary>Zoom in two levels.</summary>
    public readonly Shortcut ZoomInMore = new(
        nameof(ZoomInMore),
        "Map",
        "Zoom in two levels",
        ShortcutScope.Map,
        [new(K.OemPlus, KeyModifiers.Alt), new(K.Add, KeyModifiers.Alt)]
    );

    /// <summary>Zoom out two levels.</summary>
    public readonly Shortcut ZoomOutMore = new(
        nameof(ZoomOutMore),
        "Map",
        "Zoom out two levels",
        ShortcutScope.Map,
        [new(K.OemMinus, KeyModifiers.Alt), new(K.Subtract, KeyModifiers.Alt)]
    );
}
