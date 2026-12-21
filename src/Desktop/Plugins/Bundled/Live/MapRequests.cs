using System.Net;
using Avalonia;

namespace AtlasForge.Core;

// Shared across views. A pause, document change or quick resume must not bypass Retry-After.
internal sealed class MapRequests(HttpClient client, TimeProvider clock)
{
    readonly SemaphoreSlim slot = new(1, 1);
    DateTimeOffset next;
    internal DateTimeOffset RetryAt { get; private set; }
    string? failure;

    internal async Task<List<Feature>> Fetch(Rect bounds, CancellationToken ct)
    {
        await slot.WaitAsync(ct);
        try
        {
            return await FetchPart(bounds, ct, 0);
        }
        finally
        {
            slot.Release();
        }
    }

    async Task<List<Feature>> FetchPart(Rect bounds, CancellationToken ct, int depth)
    {
        var now = clock.GetUtcNow();
        if (now < RetryAt)
            throw new InvalidOperationException(failure);
        if (next > now)
            await Task.Delay(next - now, clock, ct);
        ct.ThrowIfCancellationRequested();
        next = clock.GetUtcNow().AddMilliseconds(500);
        string url = "https://api.openstreetmap.org/api/0.6/map.json?bbox=" + Osm.FormatBounds(bounds);
        using var response = await client.GetAsync(url, ct);
        if (response.IsSuccessStatusCode)
        {
            using var stream = await response.Content.ReadAsStreamAsync(ct);
            return Osm.ReadJson(stream);
        }

        var status = response.StatusCode;
        var message = $"HTTP {(int)status} {response.ReasonPhrase}";
        var reason = "";
        if (response.Content.Headers.ContentType?.MediaType == "text/plain")
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            reason = string.Join(
                " ",
                body[..Math.Min(240, body.Length)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            );
        }
        now = clock.GetUtcNow();
        RetryAt = Backoff(response, now);
        if (RetryAt > now)
        {
            var hint = (int)status is 429 or 509 ? "Download limit reached. " : "";
            failure =
                $"{hint}{message}\n{reason}\n\nTry again after {RetryAt.LocalDateTime:G}. For large areas, open a local OSM extract.";
            throw new InvalidOperationException(failure);
        }

        // Only split known size errors. Retrying arbitrary 400 responses multiplies bad requests.
        if (
            status == HttpStatusCode.RequestEntityTooLarge
            || status == HttpStatusCode.BadRequest
                && (
                    reason.Contains("too many nodes", StringComparison.OrdinalIgnoreCase)
                    || reason.Contains("maximum bbox", StringComparison.OrdinalIgnoreCase)
                )
        )
        {
            if (depth >= DownloadLimits.MaxSubdivisionDepth)
                throw new InvalidOperationException($"{message} · Area too dense. Open a local OSM extract.");
            var result = new List<Feature>();
            var size = bounds.Size / 2;
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++)
                result.AddRange(
                    await FetchPart(
                        new Rect(
                            bounds.X + x * size.Width,
                            bounds.Y + y * size.Height,
                            size.Width,
                            size.Height
                        ),
                        ct,
                        depth + 1
                    )
                );
            return result;
        }
        throw new HttpRequestException($"{message}\n{reason}".TrimEnd());
    }

    internal static DateTimeOffset Backoff(HttpResponseMessage response, DateTimeOffset now)
    {
        var retry = response.Headers.RetryAfter;
        var until = retry?.Date ?? now + (retry?.Delta ?? TimeSpan.Zero);
        if (until > now)
            return until;
        return (int)response.StatusCode switch
        {
            429 or 509 or 403 => now.AddMinutes(1),
            >= 500 => now.AddSeconds(15),
            _ => now,
        };
    }
}
