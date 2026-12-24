using Avalonia.Media;

namespace AtlasForge;

/// <summary>Receives camera updates for editable data. Use Editor.MergeAsync and cancel outstanding work on Reset.</summary>
public interface IDataSource
{
    /// <summary>Capture a thread-safe test for positions with complete downloads. Null means coverage is unknown.</summary>
    Func<Avalonia.Point, bool>? CaptureCoverage() => null;

    /// <summary>Whether network requests are allowed.</summary>
    bool Online { get; set; }

    /// <summary>Whether independent layers may download while this source is unavailable. Respect manual pauses.</summary>
    bool AllowLayerDownloads => Online;

    /// <summary>Refresh the visible area. Avoid network work for local documents.</summary>
    void ViewChanged(Editor editor);

    /// <summary>Cancel downloads and discard document-specific state.</summary>
    void Reset();
}

/// <summary>Optional atlas.feature-loading service for loading individual OSM objects into the active map.</summary>
public interface IFeatureLoader
{
    /// <summary>Fetch a published object and available geometry by ID. Merge without replacing local edits.
    /// Call only on a connected map with its active data source online.</summary>
    Task LoadAsync(Key key, CancellationToken token);
}

/// <summary>Low zoom map provider. The host selects the last registered provider.</summary>
public interface ITileSource
{
    /// <summary>Return true to display overview tiles at this camera position.</summary>
    bool UseOverview(Camera camera);

    /// <summary>Stop outstanding work when a different provider takes over.</summary>
    void Deactivate() { }

    /// <summary>All visible tiles have arrived.</summary>
    bool IsReady { get; }

    /// <summary>Start or cancel work based on Camera.Overview and invalidate the surface when ready.</summary>
    void ViewChanged(Editor editor);

    /// <summary>Paint in logical pixels below the registered overlays.</summary>
    void Draw(Editor editor, DrawingContext context);
}

/// <summary>Display preferences shared by vector and overlay plugins.</summary>
public interface IVertexDisplay
{
    /// <summary>Whether to show untagged vertices when zoomed in.</summary>
    bool Nodes { get; }

    /// <summary>Invalidate any overlays that depend on vertex visibility.</summary>
    event Action? Changed;
}

/// <summary>Background visibility used by vector layers when choosing fill opacity.</summary>
public interface IBackgroundLayer
{
    /// <summary>True while this layer is visible.</summary>
    bool Active { get; }
}
