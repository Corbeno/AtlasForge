using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AtlasForge;

/// <summary>Request a nearby node or a position on a way.</summary>
/// <param name="Position">Pointer or dragged node in world coordinates.</param>
/// <param name="Radius">Maximum search distance in world units.</param>
/// <param name="Modifiers">Held keys, including any temporary bypass.</param>
/// <param name="Moving">Exclude this node, its ways and the other vertices of those ways.</param>
/// <param name="Extending">Exclude segments of the way being extended.</param>
/// <param name="NodesOnly">Ignore way segments.</param>
public readonly record struct SnapQuery(
    Point Position,
    double Radius,
    KeyModifiers Modifiers = KeyModifiers.None,
    Key? Moving = null,
    Key? Extending = null,
    bool NodesOnly = false
);

/// <summary>Proposed location for a drawing or drag. The editing tool makes any changes.</summary>
/// <param name="Key">An existing node or way.</param>
/// <param name="Position">Node position or a point inside the segment in world coordinates.</param>
/// <param name="Segment">Zero for a node. For a way, the index of the segment's second vertex.</param>
public sealed record SnapHit(Key Key, Point Position, int Segment = 0);

/// <summary>Optional snapping provider for the atlas.snapping capability.</summary>
public interface ISnappingService
{
    /// <summary>Find a target on the UI thread without modifying the document. Return null to leave the pointer unsnapped.</summary>
    SnapHit? Find(Document document, SnapQuery query);

    /// <summary>Return a fresh control for the drawing settings, or null for no settings.</summary>
    Control? CreateSettings(Editor editor) => null;
}
