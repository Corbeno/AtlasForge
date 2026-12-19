using Avalonia.Input;

namespace AtlasForge;

/// <summary>Optional snapping provider for the atlas.snapping capability.</summary>
public interface ISnappingService
{
    /// <summary>Look up a node near a surface position using the current settings and modifiers.</summary>
    /// <param name="p">Pointer position in logical pixels relative to Editor.Surface, for example editor.Mouse.</param>
    /// <param name="mods">Modifiers from the pointer event. The default provider checks these for a snapping bypass.</param>
    /// <returns>A nearby node shape, or null if no node qualifies or snapping is disabled or bypassed.</returns>
    Shape? SnapAt(Avalonia.Point p, KeyModifiers mods);
}
