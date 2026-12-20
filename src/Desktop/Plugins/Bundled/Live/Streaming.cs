using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Threading;

namespace AtlasForge.Core;

/// <summary>Region used to download editable OSM data at the reference zoom.</summary>
/// <param name="X">Column from the west edge.</param>
/// <param name="Y">Row from the north edge.</param>
public readonly record struct Tile(int X, int Y)
{
    /// <summary>Tile rectangle in world coordinates.</summary>
    public Rect Bounds =>
        new(
            X * MapDefaults.TilePixels,
            Y * MapDefaults.TilePixels,
            MapDefaults.TilePixels,
            MapDefaults.TilePixels
        );

    /// <summary>Format a world rectangle as west, south, east and north in degrees for an OSM request.</summary>
    public static string Query(Rect r) =>
        FormattableString.Invariant(
            $"{Mercator.Lon(r.Left):F8},{Mercator.Lat(r.Bottom):F8},{Mercator.Lon(r.Right):F8},{Mercator.Lat(r.Top):F8}"
        );

    /// <summary>Enumerate download tiles covering a world rectangle. Use a small region at editing zoom.</summary>
    public static IEnumerable<Tile> Across(Rect r)
    {
        var a = Mercator.Clamp(r.TopLeft);
        var b = Mercator.Clamp(r.BottomRight);
        for (int y = (int)(a.Y / MapDefaults.TilePixels); y <= (int)(b.Y / MapDefaults.TilePixels); y++)
        for (int x = (int)(a.X / MapDefaults.TilePixels); x <= (int)(b.X / MapDefaults.TilePixels); x++)
            yield return new(x, y);
    }
}

/// <summary>Root of an OSM JSON response.</summary>
/// <param name="Elements">Objects returned by the map server.</param>
public record MapResponse(ApiElement[] Elements);

/// <summary>One relation entry in an OSM JSON response.</summary>
/// <param name="Type">Object type, such as way.</param>
/// <param name="Ref">Numeric ID of the referenced object.</param>
/// <param name="Role">How the object participates in the relation.</param>
public record ApiMember(string Type, long Ref, string Role);

/// <summary>OSM object as returned by the JSON API. Call Convert to project node coordinates.</summary>
/// <param name="Type">node, way or relation.</param>
/// <param name="Id">OSM object number.</param>
/// <param name="Version">Server version.</param>
/// <param name="Lat">Node latitude in degrees.</param>
/// <param name="Lon">Node longitude in degrees.</param>
/// <param name="Nodes">Ordered node IDs for ways.</param>
/// <param name="Tags">Optional key-value pairs.</param>
/// <param name="Members">Ordered references for relations.</param>
public record ApiElement(
    string Type,
    long Id,
    int Version,
    double Lat,
    double Lon,
    long[]? Nodes,
    Dictionary<string, string>? Tags,
    ApiMember[]? Members
)
{
    static Kind KindFor(string type) =>
        type switch
        {
            "node" => Kind.Node,
            "way" => Kind.Way,
            "relation" => Kind.Relation,
            _ => throw new InvalidDataException("Unsupported element type"),
        };

    /// <summary>Build an immutable feature. Throws InvalidDataException for an unknown object type.</summary>
    public Feature Convert()
    {
        var kind = KindFor(Type);
        return new(
            new(kind, Id),
            Version,
            kind == Kind.Node ? Mercator.Project(Lat, Lon) : default,
            Nodes ?? [],
            Tags,
            Members?.Select(m => new Member(new(KindFor(m.Type), m.Ref), m.Role)).ToArray()
        );
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MapResponse))]
partial class MapJson : JsonSerializerContext { }

/// <summary>Requests editable map data for the current view. Use Editor.Downloads to share the editor's loader.</summary>
public class Downloader
{
    static readonly MapRequests Requests = new(Network.Create(), TimeProvider.System);

    /// <summary>Tiles already downloaded in this session. Use Reset to start over.</summary>
    public readonly HashSet<Tile> Loaded = new();
    bool live = true;

    /// <summary>Raised when downloads pause, resume or report a different error.</summary>
    public event Action? LiveChanged;

    /// <summary>The error that paused downloads, cleared on resume or reset.</summary>
    public string? Error { get; private set; }

    /// <summary>Allow or pause downloads. Call ViewChanged to schedule work for the current camera.</summary>
    public bool Live
    {
        get => live;
        set => SetLive(value);
    }

    void SetLive(bool enabled, string? error = null)
    {
        if (live == enabled && Error == error)
            return;
        live = enabled;
        Error = error;
        LiveChanged?.Invoke();
    }

    internal void PauseWithError(Exception error)
    {
        var reason = error is OperationCanceledException ? "The request timed out." : error.Message;
        SetLive(false, $"OpenStreetMap editing API\n{reason}");
        ViewChanged();
    }

    readonly Camera camera;
    readonly Func<List<Feature>, CancellationToken, Task> receive;
    readonly Dictionary<Tile, CancellationTokenSource> active = new();
    readonly HashSet<Tile> merging = new();
    readonly DispatcherTimer timer = new()
    {
        Interval = TimeSpan.FromMilliseconds(DownloadLimits.ScheduleDelayMs),
    };
    CancellationTokenSource lifetime = new();

    /// <summary>Create a loader on the UI thread.</summary>
    /// <param name="cam">Camera whose visible area determines which tiles to request.</param>
    /// <param name="add">Receive a batch and its cancellation token. An editor can use MergeAsync.</param>
    public Downloader(Camera cam, Func<List<Feature>, CancellationToken, Task> add)
    {
        camera = cam;
        receive = add;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Schedule();
        };
    }

    /// <summary>Cancel outstanding work and forget loaded tiles. Pass true to enable further downloads.</summary>
    public void Reset(bool live)
    {
        timer.Stop();
        lifetime.Cancel();
        lifetime.Dispose();
        lifetime = new();
        active.Clear();
        merging.Clear();
        Loaded.Clear();
        Live = live;
    }

    bool Enabled =>
        Live && camera.Zoom >= Camera.EditingZoom && camera.Size.Width > 0 && camera.Size.Height > 0;

    /// <summary>Schedule requests for the new view or stop requesting tiles outside editing mode.</summary>
    public void ViewChanged()
    {
        timer.Stop();
        foreach (var (tile, request) in active.ToArray())
            if (!merging.Contains(tile) && (!Enabled || !camera.View.Intersects(tile.Bounds)))
                request.Cancel();
        if (Enabled)
            timer.Start();
    }

    void Schedule()
    {
        if (!Enabled || timer.IsEnabled)
            return;
        var visible = Tile.Across(camera.View)
            .Where(t => !Loaded.Contains(t))
            .OrderBy(t => (t.Bounds.Center - camera.Center).ToVector().Length)
            .ToArray();
        foreach (var (tile, request) in active.ToArray())
            if (!merging.Contains(tile) && !visible.Contains(tile))
                request.Cancel();
        foreach (var tile in visible)
        {
            if (active.Count > merging.Count)
                break;
            if (active.ContainsKey(tile))
                continue;
            var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            active.Add(tile, request);
            Load(tile, request, lifetime.Token);
        }
    }

    async void Load(Tile tile, CancellationTokenSource request, CancellationToken document)
    {
        var ct = request.Token;
        try
        {
            var rows = await Task.Run(() => Requests.Fetch(tile.Bounds, ct), ct);
            ct.ThrowIfCancellationRequested();
            // Release the network slot before merging, but never interrupt an in-document commit.
            merging.Add(tile);
            Schedule();
            await receive(rows, document);
            document.ThrowIfCancellationRequested();
            Loaded.Add(tile);
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && !document.IsCancellationRequested)
                PauseWithError(ex);
        }
        finally
        {
            if (!document.IsCancellationRequested)
            {
                active.Remove(tile);
                merging.Remove(tile);
                if (!timer.IsEnabled)
                    Schedule();
            }
            request.Dispose();
        }
    }

    /// <summary>Convert an OSM JSON response stream to projected features. Use Osm.Read for XML.</summary>
    public static List<Feature> Parse(Stream stream)
    {
        var elements = JsonSerializer.Deserialize(stream, MapJson.Default.MapResponse)?.Elements
            ?? throw new InvalidDataException("Missing OSM elements");
        var list = new List<Feature>(elements.Length);
        foreach (var element in elements)
            list.Add(element.Convert());
        return list;
    }
}
