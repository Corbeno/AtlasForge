using Avalonia.Media;

namespace AtlasForge;

/// <summary>Receives camera updates for editable data. Use Editor.MergeAsync and cancel outstanding work on Reset.</summary>
public interface IDataSource
{
    /// <summary>Thread-safe coverage check in world coordinates. Null means coverage is unknown.</summary>
    Func<Avalonia.Point, bool>? CaptureCoverage() => null;

    /// <summary>Pause or resume editable data downloads independently of overview tiles.</summary>
    bool Online { get; set; }

    /// <summary>This also runs for local files. Check Editor.IsLocal before requesting data.</summary>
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

/// <summary>Overview tiles replace editable geometry at low zoom on live maps.</summary>
public interface ITileSource
{
    /// <summary>Return true to display overview tiles at this camera position.</summary>
    bool UseOverview(Camera camera);

    /// <summary>Stop outstanding work when a different provider takes over.</summary>
    void Deactivate() { }

    /// <summary>All visible tiles have arrived.</summary>
    bool IsReady { get; }

    /// <summary>Request tiles while Camera.Overview is true. Invalidate Editor.Surface as tiles arrive.</summary>
    void ViewChanged(Editor editor);

    /// <summary>Paint in logical pixels below the registered overlays.</summary>
    void Draw(Editor editor, DrawingContext context);
}

/// <summary>Display preferences shared by vector and overlay plugins.</summary>
public interface IVertexDisplay
{
    /// <summary>Return null to hide map nodes, zero for minimum detail or one for full detail.</summary>
    /// <param name="zoom">Current camera zoom. Intermediate results gradually increase detail.</param>
    double? NodeDetail(double zoom);

    /// <summary>Whether to reveal vertex handles on hover, independently of map symbols.</summary>
    bool ShowHoverHandles { get; }

    /// <summary>Invalidate any overlays that depend on vertex visibility.</summary>
    event Action? Changed;
}

/// <summary>Background visibility used by vector layers when choosing fill opacity.</summary>
public interface IBackgroundLayer
{
    /// <summary>True while this layer is visible.</summary>
    bool Active { get; }
}
