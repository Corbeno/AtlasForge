using Avalonia;
using Avalonia.Controls;

namespace AtlasForge;

/// <summary>Workspace edges available for tabbed plugin panels.</summary>
public enum DockSide
{
    /// <summary>Before the map.</summary>
    Left,

    /// <summary>To the right of the map.</summary>
    Right,

    /// <summary>Below the map.</summary>
    Bottom,
}

internal readonly record struct DockDefaults(
    DockSide Side,
    bool Floating = false,
    Size? Size = null,
    Point? Position = null,
    bool RememberVisibility = true,
    double MinimumWidth = 280
);

public sealed partial class PluginBuilder
{
    internal readonly Dictionary<
        string,
        (
            string Title,
            DockDefaults Defaults,
            Func<Editor, Control> Build,
            int Order,
            bool InitiallyVisible,
            Action<Editor>? Close
        )?
    > Docks = new();

    /// <summary>Register a movable panel. Users can override its placement or reset to these defaults.</summary>
    /// <param name="id">Stable, plugin-prefixed ID used to remember placement.</param>
    /// <param name="title">Tab and floating window title.</param>
    /// <param name="side">Default dock edge, also used when a floating window returns to the editor.</param>
    /// <param name="build">Build an unattached control once per editor.</param>
    /// <param name="order">Lower values register first.</param>
    /// <param name="initiallyVisible">Show on first use. Later launches restore the user's visibility choice.</param>
    /// <param name="initiallyFloating">Open in a separate window by default.</param>
    /// <param name="floatingSize">Initial width and height in logical pixels.</param>
    /// <param name="floatingPosition">Initial offset in logical pixels from the editor client area's top left.</param>
    /// <param name="close">Optional action for the header close button. Hide the panel or update your plugin state here.</param>
    public void Dock(
        string id,
        string title,
        DockSide side,
        Func<Editor, Control> build,
        int order = 100,
        bool initiallyVisible = true,
        bool initiallyFloating = false,
        Size? floatingSize = null,
        Point? floatingPosition = null,
        Action<Editor>? close = null
    )
    {
        if (!Enum.IsDefined(side))
            throw new ArgumentOutOfRangeException(nameof(side));
        if (
            floatingSize is { } size
            && (
                !double.IsFinite(size.Width)
                || !double.IsFinite(size.Height)
                || size.Width <= 0
                || size.Height <= 0
            )
        )
            throw new ArgumentOutOfRangeException(nameof(floatingSize));
        if (floatingPosition is { } point && (!double.IsFinite(point.X) || !double.IsFinite(point.Y)))
            throw new ArgumentOutOfRangeException(nameof(floatingPosition));
        Docks[id] = (
            title,
            new(side, initiallyFloating, floatingSize, floatingPosition),
            build,
            order,
            initiallyVisible,
            close
        );
    }

    /// <summary>Suppress a previously registered tab.</summary>
    public void RemoveDock(string id) => Docks[id] = null;
}

partial class Editor
{
    const string InspectorId = "atlas.inspector";
    readonly DockController docking;

    Control DockWorkspace(Control map)
    {
        var workspace = docking.BuildWorkspace(map, mapControls);
        docking.RegisterDock(
            InspectorId,
            "Inspector",
            new(DockSide.Right, RememberVisibility: false, MinimumWidth: 318),
            sidebar,
            false,
            () =>
            {
                if (ApplyPendingEdits())
                    Select(null);
            },
            "Deselect"
        );
        foreach (var (owner, id, item) in plugins.Resolve(p => p.Docks).OrderBy(x => x.Item.Order))
            owner.Attempt("dock/" + id, () =>
                docking.RegisterDock(
                    id,
                    item.Title,
                    item.Defaults,
                    item.Build(this),
                    item.InitiallyVisible,
                    item.Close == null ? null : () => owner.Attempt("close/" + id, () => item.Close(this))
                )
            );
        docking.RestoreSelection();
        return workspace;
    }

    /// <summary>True for the selected tab in a docked or floating group.</summary>
    public bool IsDockActive(string id) => docking.IsDockActive(id);

    /// <summary>Show and select a panel or hide it without discarding its content. Restores visibility on launch. Returns false for an unknown ID.</summary>
    public bool SetDockVisible(string id, bool visible) => docking.SetDockVisible(id, visible);

    /// <summary>Move and select a tab. The new edge is remembered across launches.</summary>
    public bool MoveDock(string id, DockSide side) => docking.MoveDock(id, side);

    internal void ResetDocks() => docking.ResetDocks();
}
