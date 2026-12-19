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

    /// <summary>Pan left.</summary>
    public readonly Shortcut PanLeft = new(
        nameof(PanLeft),
        "Map",
        "Pan left",
        ShortcutScope.Map,
        [new(K.Left)]
    );

    /// <summary>Pan left farther.</summary>
    public readonly Shortcut PanLeftMore = new(
        nameof(PanLeftMore),
        "Map",
        "Pan left farther",
        ShortcutScope.Map,
        [new(K.Left, KeyModifiers.Alt)]
    );

    /// <summary>Pan right.</summary>
    public readonly Shortcut PanRight = new(
        nameof(PanRight),
        "Map",
        "Pan right",
        ShortcutScope.Map,
        [new(K.Right)]
    );

    /// <summary>Pan right farther.</summary>
    public readonly Shortcut PanRightMore = new(
        nameof(PanRightMore),
        "Map",
        "Pan right farther",
        ShortcutScope.Map,
        [new(K.Right, KeyModifiers.Alt)]
    );

    /// <summary>Pan up.</summary>
    public readonly Shortcut PanUp = new(nameof(PanUp), "Map", "Pan up", ShortcutScope.Map, [new(K.Up)]);

    /// <summary>Pan up farther.</summary>
    public readonly Shortcut PanUpMore = new(
        nameof(PanUpMore),
        "Map",
        "Pan up farther",
        ShortcutScope.Map,
        [new(K.Up, KeyModifiers.Alt)]
    );

    /// <summary>Pan down.</summary>
    public readonly Shortcut PanDown = new(
        nameof(PanDown),
        "Map",
        "Pan down",
        ShortcutScope.Map,
        [new(K.Down)]
    );

    /// <summary>Pan down farther.</summary>
    public readonly Shortcut PanDownMore = new(
        nameof(PanDownMore),
        "Map",
        "Pan down farther",
        ShortcutScope.Map,
        [new(K.Down, KeyModifiers.Alt)]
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
