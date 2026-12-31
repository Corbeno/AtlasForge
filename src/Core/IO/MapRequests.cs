using System.Net;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>Serializes OpenStreetMap editing API requests and respects server cooldowns.</summary>
/// <param name="client">Client for an isolated queue. Use Shared for the public server.</param>
/// <param name="clock">Time source for request spacing and retries.</param>
public sealed class MapRequests(HttpClient client, TimeProvider clock)
{
    /// <summary>One queue for all windows and plugins using the public editing API.</summary>
    public static MapRequests Shared { get; } = new(Network.Create(), TimeProvider.System);

    readonly SemaphoreSlim slot = new(1, 1);
    DateTimeOffset next;

    /// <summary>Earliest retry after a server error.</summary>
    public DateTimeOffset RetryAt { get; private set; }
    string? failure;

    /// <summary>Download a projected rectangle. A positive depth allows retries in smaller regions after size errors.</summary>
    public Task<List<Feature>> Fetch(Rect bounds, CancellationToken ct, int maxSubdivisionDepth = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxSubdivisionDepth);
        return Serialized(
            () => FetchPart(bounds, ct, maxSubdivisionDepth == 0 ? null : maxSubdivisionDepth),
            ct
        );
    }

    /// <summary>Download a published object with its available geometry.</summary>
    public Task<List<Feature>> FetchObject(Key key, CancellationToken ct)
    {
        if (key.Id <= 0 || !Enum.IsDefined(key.Type))
            throw new ArgumentOutOfRangeException(nameof(key));
        var kind = key.Type.ToString().ToLowerInvariant();
        var suffix = key.Type == Kind.Node ? "" : "/full";
        return Serialized(() => Request($"{kind}/{key.Id}{suffix}.json", ct), ct);
    }

    async Task<List<Feature>> Serialized(Func<Task<List<Feature>>> fetch, CancellationToken ct)
    {
        await slot.WaitAsync(ct);
        try
        {
            return await fetch();
        }
        finally
        {
            slot.Release();
        }
    }

    Task<List<Feature>> FetchPart(Rect bounds, CancellationToken ct, int? depth) =>
        Request("map.json?bbox=" + Osm.FormatBounds(bounds), ct, bounds, depth);

    async Task<List<Feature>> Request(
        string path,
        CancellationToken ct,
        Rect? region = null,
        int? depth = null
    )
    {
        var now = clock.GetUtcNow();
        if (now < RetryAt)
            throw new InvalidOperationException(failure);
        if (next > now)
            await Task.Delay(next - now, clock, ct);
        ct.ThrowIfCancellationRequested();
        next = clock.GetUtcNow().AddMilliseconds(500);
        string url = "https://api.openstreetmap.org/api/0.6/" + path;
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

        if (region is not { } bounds)
        {
            if (status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                throw new InvalidOperationException(
                    "OpenStreetMap could not find this object. It may have been deleted."
                );
            throw new HttpRequestException($"{message}\n{reason}".TrimEnd());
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
            if (depth == null)
                throw new InvalidOperationException(
                    $"{message} · Area too large. Select a smaller rectangle.\n{reason}".TrimEnd()
                );
            if (depth == 0)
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
                        depth - 1
                    )
                );
            return result;
        }
        throw new HttpRequestException($"{message}\n{reason}".TrimEnd());
    }

    /// <summary>Get the retry time for an HTTP response, using Retry-After when provided.</summary>
    public static DateTimeOffset Backoff(HttpResponseMessage response, DateTimeOffset now)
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
