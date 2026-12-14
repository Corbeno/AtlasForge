using System.Net;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

public readonly record struct ImageryOffset(double East, double North)
{
    public Point Project(Point center) => new Point(East, -North) / Mercator.Meters(center);

    public ImageryOffset Drag(Point delta, Camera camera)
    {
        var m = Mercator.Meters(camera.Center) / camera.Scale;
        return new(East + delta.X * m, North - delta.Y * m);
    }
}

// Visible tiles only. Keep imagery in a bounded session cache, separate from the OSM disk cache.
public sealed class ImageryLayer(Action redraw, Action<string> status) : IDisposable
{
    public const string Credit =
        "Esri World Imagery · Esri, Vantor, Earthstar Geographics, GIS User Community";
    const int MaxZoom = 19;
    const int FallbackZoom = 14;
    static readonly HttpClient client = Network.Create();
    readonly Dictionary<Raster, CancellationTokenSource> pending = new();
    readonly HashSet<Raster> missing = new();
    readonly List<Raster> visible = new();
    readonly Dictionary<Raster, Bitmap> images = new();
    readonly HashSet<Raster> needed = new();
    readonly DispatcherTimer timer = new();
    DateTimeOffset retry;
    bool online;
    bool disposed;
    public bool Active { get; private set; }
    internal Point Shift { get; private set; }
    internal IReadOnlyList<Raster> Visible => visible;
    internal IReadOnlyDictionary<Raster, Bitmap> Images => images;
    public int Ready => visible.Count(k => images.ContainsKey(Available(k)));
    public int Total => visible.Count;

    internal static string Url(Raster key) =>
        $"https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{key.Z}/{key.Y}/{key.X}?blankTile=false";

    internal static IEnumerable<Raster> Coverage(Camera camera, Point shift)
    {
        var view = new Rect(camera.View.TopLeft - shift, camera.View.Size);
        var z = Math.Clamp((int)Math.Floor(camera.Zoom + 0.5), 0, MaxZoom);
        return Raster.Visible(view, z).OrderBy(k => (k.Bounds.Center - view.Center).ToVector().Length);
    }

    Raster Available(Raster key)
    {
        while (key.Z > FallbackZoom && missing.Contains(key))
            key = key.Parent;
        return key;
    }

    public void Update(Camera camera, bool enabled, bool network, ImageryOffset offset)
    {
        if (disposed || !enabled && !Active)
            return;
        Active = enabled;
        online = network;
        Shift = offset.Project(camera.Center);
        visible.Clear();
        if (enabled)
            visible.AddRange(Coverage(camera, Shift));
        needed.Clear();
        foreach (var key in visible)
            needed.Add(Available(key));
        foreach (var (key, request) in pending)
            if (!online || !needed.Contains(key))
                request.Cancel();
        if (!enabled)
        {
            timer.Stop();
            missing.Clear();
            return;
        }
        if (!online)
        {
            timer.Stop();
            status("Imagery paused");
        }
        else if (!timer.IsEnabled)
            Schedule(RenderMetrics.TileScheduleMs);
    }

    void Schedule(double ms)
    {
        timer.Stop();
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        timer.Tick -= Tick;
        timer.Tick += Tick;
        timer.Start();
    }

    void Tick(object? sender, EventArgs args)
    {
        timer.Stop();
        Pump();
    }

    void Pump()
    {
        if (disposed || !Active || !online || timer.IsEnabled)
            return;
        var delay = (retry - DateTimeOffset.UtcNow).TotalMilliseconds;
        if (delay > 0)
        {
            Schedule(delay);
            return;
        }
        foreach (var tile in visible)
        {
            if (pending.Count >= DownloadLimits.ParallelRequests)
                break;
            var key = Available(tile);
            if (images.ContainsKey(key) || pending.ContainsKey(key) || missing.Contains(key))
                continue;
            var request = new CancellationTokenSource();
            pending.Add(key, request);
            Load(key, request);
        }
        status(
            Ready == Total ? "Esri World Imagery"
            : pending.Count == 0 ? "Partial coverage"
            : $"Imagery · {Ready}/{Total}"
        );
    }

    static async Task<Bitmap?> Fetch(Raster key, CancellationToken token)
    {
        using var response = await client.GetAsync(Url(key), token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
            return null;
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var image = new Bitmap(stream);
        if (
            image.PixelSize.Width == MapDefaults.TilePixels
            && image.PixelSize.Height == MapDefaults.TilePixels
        )
            return image;
        image.Dispose();
        return null;
    }

    async void Load(Raster key, CancellationTokenSource request)
    {
        try
        {
            var image = await Task.Run(() => Fetch(key, request.Token), request.Token);
            if (disposed || request.IsCancellationRequested)
            {
                image?.Dispose();
                return;
            }
            if (image == null)
            {
                if (missing.Count >= RenderMetrics.TileCacheSize * 4)
                    missing.RemoveWhere(k => !visible.Any(v => k.Bounds.Intersects(v.Bounds)));
                missing.Add(key);
                needed.Remove(key);
                needed.Add(Available(key));
                return;
            }
            images.Add(key, image);
            while (images.Count > Math.Max(RenderMetrics.TileCacheSize, needed.Count))
            {
                var old = images.Keys.First(k => !needed.Contains(k));
                images.Remove(old, out var victim);
                victim!.Dispose();
            }
            redraw();
        }
        catch (Exception e)
        {
            if (!request.IsCancellationRequested && !disposed)
            {
                retry = DateTimeOffset.UtcNow.AddSeconds(
                    e
                        is HttpRequestException
                        {
                            StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden
                        }
                        ? 60
                        : 8
                );
                status("Imagery unavailable · retrying");
                System.Diagnostics.Trace.WriteLine(e.Message);
            }
        }
        finally
        {
            pending.Remove(key);
            request.Dispose();
            Pump();
        }
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        foreach (var request in pending.Values)
            request.Cancel();
        foreach (var image in images.Values)
            image.Dispose();
        images.Clear();
    }
}
