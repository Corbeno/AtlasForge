using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

/// <summary>Manages the low-zoom raster map. The Live plugin owns this instance.</summary>
public sealed class Overview : IDisposable
{
    internal const int TileCacheSize = 192;
    const int TileScheduleMs = 105;
    readonly Camera camera;
    readonly Action redraw;
    readonly Action<string> log;
    readonly Dictionary<Raster, RasterCache.Image> images = new();
    readonly Dictionary<Raster, CancellationTokenSource> requests = new();
    readonly HashSet<Raster> missed = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(TileScheduleMs) };
    readonly List<Raster> visible = new();
    bool active;
    internal bool Online { get; private set; }
    bool closed;
    DateTimeOffset retry;
    int failures;
    IDisposable? retryTimer;
    internal event Action<string?>? ErrorChanged;

    /// <summary>Visible tiles with a cached image at the requested zoom.</summary>
    public int Ready => visible.Count(images.ContainsKey);

    /// <summary>Number of tiles requested by the current view.</summary>
    public int Total => visible.Count;

    /// <summary>Create a raster map for a camera.</summary>
    /// <param name="camera">Provides the view and zoom.</param>
    /// <param name="redraw">Request a repaint as images arrive.</param>
    /// <param name="log">Report download or cache messages.</param>
    public Overview(Camera camera, Action redraw, Action<string> log)
    {
        this.camera = camera;
        this.redraw = redraw;
        this.log = log;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Schedule();
        };
    }

    /// <summary>Update coverage for the camera. Pass false for network to avoid new online requests.</summary>
    public void Change(bool enabled, bool network)
    {
        if (!enabled && !active)
            return;
        var oldZ = visible.Count == 0 ? -1 : visible[0].Z;
        bool paused = Online && !network;
        if (Online != network || active != enabled)
            missed.Clear();
        active = enabled;
        Online = network;
        visible.Clear();
        if (active)
        {
            int z = Math.Clamp(
                (int)Math.Round(camera.Zoom, MidpointRounding.AwayFromZero),
                0,
                MapDefaults.ReferenceZoom
            );
            visible.AddRange(
                Raster
                    .Visible(camera.View, z)
                    .OrderBy(t => (t.Bounds.Center - camera.Center).ToVector().Length)
            );
            missed.RemoveWhere(k => !visible.Contains(k));
        }
        TrimCache();
        foreach (var (key, ct) in requests.ToArray())
            if (!visible.Contains(key) || paused)
                ct.Cancel();
        if ((!enabled || paused) && failures > 0)
        {
            failures = 0;
            ErrorChanged?.Invoke(null);
        }
        if (visible.Count == 0 || oldZ != visible[0].Z)
            timer.Stop();
        if (enabled && !timer.IsEnabled)
            timer.Start();
    }

    // A no-store image belongs only to the current display, never to a fallback or later visit.
    internal static IEnumerable<Raster> Evictions(
        IReadOnlyCollection<Raster> cached,
        IReadOnlyCollection<Raster> visible,
        Func<Raster, bool> noStore
    )
    {
        var excess = cached.Count - Math.Max(TileCacheSize, visible.Count);
        foreach (var key in cached)
            if (noStore(key) && !visible.Contains(key))
            {
                excess--;
                yield return key;
            }
        foreach (var key in cached.Where(k => !noStore(k) && !visible.Contains(k)).Take(excess))
            yield return key;
    }

    void TrimCache()
    {
        foreach (var key in Evictions(images.Keys, visible, k => images[k].NoStore))
        {
            images.Remove(key, out var victim);
            victim!.Bitmap.Dispose();
        }
    }

    void Schedule()
    {
        if (closed || !active)
            return;
        var now = DateTimeOffset.UtcNow;
        foreach (var key in visible)
        {
            if (requests.Count >= DownloadLimits.ParallelRequests)
                break;
            if (requests.ContainsKey(key) || missed.Contains(key))
                continue;
            if (images.TryGetValue(key, out var entry) && (!Online || entry.Expires > now))
                continue;
            if (Online && now < retry)
                return;
            var cancel = new CancellationTokenSource();
            requests.Add(key, cancel);
            Request(key, cancel, Online);
        }
    }

    async void Request(Raster key, CancellationTokenSource cancel, bool network)
    {
        try
        {
            var result = await Task.Run(() => RasterCache.Get(key, network, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || closed)
            {
                result?.Bitmap.Dispose();
                return;
            }
            if (result == null)
            {
                missed.Add(key);
                return;
            }
            if (images.Remove(key, out var old))
                old.Bitmap.Dispose();
            images[key] = result;
            if (result.Expires <= DateTimeOffset.UtcNow)
                missed.Add(key);
            if (images.Count > Math.Max(TileCacheSize, visible.Count))
                TrimCache();
            if (network && failures > 0 && DateTimeOffset.UtcNow >= retry)
            {
                failures = 0;
                ErrorChanged?.Invoke(null);
            }
            redraw();
        }
        catch (Exception ex)
        {
            if (!cancel.IsCancellationRequested && active)
            {
                var now = DateTimeOffset.UtcNow;
                var until = now.AddSeconds(Math.Min(300, 8 << Math.Min(failures, 6)));
                if (ex is RasterCache.TileFailure tile && tile.RetryAt > until)
                    until = tile.RetryAt;
                if (until <= retry)
                    return;
                retry = until;
                failures++;
                var reason = ex is OperationCanceledException ? "The request timed out." : ex.Message;
                log("Map tiles · " + reason);
                ErrorChanged?.Invoke(
                    $"Overview map tiles\n{reason}\n\nDownloads will retry automatically after {retry.LocalDateTime:G}."
                );
                RetryLater();
            }
        }
        finally
        {
            requests.Remove(key);
            cancel.Dispose();
            if (!timer.IsEnabled)
                Schedule();
        }
    }

    void RetryLater()
    {
        if (closed)
            return;
        var delay = retry - DateTimeOffset.UtcNow;
        if (delay <= TimeSpan.Zero)
        {
            if (!timer.IsEnabled)
                Schedule();
            return;
        }
        retryTimer?.Dispose();
        retryTimer = DispatcherTimer.RunOnce(
            RetryLater,
            delay > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : delay
        );
    }

    /// <summary>Paint available tiles, using cached alternatives while loading.</summary>
    /// <param name="dc">Current Avalonia drawing context.</param>
    /// <param name="dpi">Display scale in physical pixels per logical pixel.</param>
    public void Draw(DrawingContext dc, double dpi)
    {
        // Draw coarser cached parents during zoom-in without requesting offscreen data.
        Point Round(Point p) => new(Math.Round(p.X * dpi) / dpi, Math.Round(p.Y * dpi) / dpi);
        Rect Dest(Rect box) => new(Round(camera.Screen(box.TopLeft)), Round(camera.Screen(box.BottomRight)));
        foreach (var key in visible)
        {
            var box = key.Bounds;
            var parent = key;
            while (parent.Z > 0 && !images.ContainsKey(parent))
                parent = parent.Parent;
            if (images.TryGetValue(parent, out var entry))
            {
                var image = entry.Bitmap;
                double ratio = image.Size.Width / parent.Span;
                var src = new Rect((box.TopLeft - parent.Bounds.TopLeft) * ratio, box.Size * ratio);
                dc.DrawImage(image, src, Dest(box));
            }
            if (parent != key && key.Z < MapDefaults.ReferenceZoom)
                foreach (var sub in Raster.Visible(box, key.Z + 1))
                    if (images.TryGetValue(sub, out var child))
                        dc.DrawImage(child.Bitmap, Dest(sub.Bounds));
        }
    }

    /// <summary>Stop tile requests and release images. Only dispose an instance you created.</summary>
    public void Dispose()
    {
        closed = true;
        retryTimer?.Dispose();
        Change(false, false);
        foreach (var image in images.Values)
            image.Bitmap.Dispose();
        images.Clear();
    }
}
