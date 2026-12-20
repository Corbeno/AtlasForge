using Avalonia;

namespace AtlasForge;

internal sealed class PlaceLookup : IDisposable
{
    readonly HttpClient client = Network.Create();
    readonly Dictionary<Uri, Place[]> cache = new();
    long nextRequest;

    internal static Uri SearchUri(string query, Point? center, double zoom)
    {
        var endpoint = Environment.GetEnvironmentVariable("ATLASFORGE_PHOTON")
            ?? "https://photon.komoot.io/api/";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new UriFormatException();

        var parameters = "lang=en&limit=20&q=" + Uri.EscapeDataString(query);
        if (center is Point c)
            parameters += FormattableString.Invariant(
                $"&lat={Mercator.Lat(c.Y):F2}&lon={Mercator.Lon(c.X):F2}&zoom={Math.Clamp((int)zoom, 0, 18)}"
            );
        return new UriBuilder(uri) { Query = parameters }.Uri;
    }

    // Called on the UI thread. Recheck the deadline if another request started during the wait.
    public async Task<Place[]> Search(string query, Camera camera, CancellationToken token)
    {
        Point? center = camera.Zoom > camera.WorldZoom ? camera.Center : null;
        var url = SearchUri(query, center, camera.Zoom);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (cache.TryGetValue(url, out var cached))
                return Place.Order(cached, query, center);
            var wait = nextRequest - Environment.TickCount64;
            if (wait <= 0)
                break;
            await Task.Delay((int)wait, token);
        }

        nextRequest = Environment.TickCount64 + 1000;
        var json = await client.GetStringAsync(url, token);
        token.ThrowIfCancellationRequested();
        var results = Place.Parse(json);
        if (cache.Count >= 64)
            cache.Remove(cache.Keys.First());
        cache[url] = results;
        return Place.Order(results, query, center);
    }

    public void Dispose() => client.Dispose();
}
