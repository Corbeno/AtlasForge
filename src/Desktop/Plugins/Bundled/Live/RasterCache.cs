using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

sealed class RasterCache
{
    static readonly HttpClient client = Network.Create();
    static readonly string template = Environment.GetEnvironmentVariable("ATLASFORGE_TILES")
        ?? "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    static readonly string server = Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(template))
    )[..12];
    static readonly string root = Path.Combine(
        Environment.GetEnvironmentVariable("ATLASFORGE_CACHE")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AtlasForge",
        "Maps",
        server
    );

    public record Headers(DateTimeOffset Expires, string? ETag, DateTimeOffset? Modified);

    public record Image(Bitmap Bitmap, DateTimeOffset Expires);

    // Separate cache namespaces prevent a provider change from mixing map styles.
    public static async Task<Image?> Get(Raster key, bool online, CancellationToken ct)
    {
        var dir = Path.Combine(root, key.Z.ToString(), key.X.ToString());
        var path = Path.Combine(dir, key.Y + ".png");
        Headers? meta = null;
        Bitmap? cached = null;
        try
        {
            if (File.Exists(path))
            {
                cached = new Bitmap(path);
                if (File.Exists(path + ".json"))
                    meta = JsonSerializer.Deserialize<Headers>(File.ReadAllBytes(path + ".json"));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            meta = null;
        }
        var now = DateTimeOffset.UtcNow;
        if (!online || cached != null && meta?.Expires > now)
            return cached == null ? null : new(cached, meta?.Expires ?? now);
        try
        {
            var url = template
                .Replace("{z}", key.Z.ToString())
                .Replace("{x}", key.X.ToString())
                .Replace("{y}", key.Y.ToString());
            using var req = new HttpRequestMessage(HttpMethod.Get, url)
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
            if (meta != null && cached != null)
            {
                if (meta.ETag != null)
                    req.Headers.TryAddWithoutValidation("If-None-Match", meta.ETag);
                req.Headers.IfModifiedSince = meta.Modified;
            }
            using var response = await client.SendAsync(req, ct).ConfigureAwait(false);
            bool valid = response.StatusCode == HttpStatusCode.NotModified && cached != null;
            if (!valid && !response.IsSuccessStatusCode)
                throw new TileFailure(response);
            var directives = response.Headers.CacheControl;
            var expiry =
                directives?.NoCache == true ? now
                : directives?.MaxAge is { } age ? now + age - (response.Headers.Age ?? TimeSpan.Zero)
                : response.Content.Headers.Expires ?? now.AddDays(7);
            var info = new Headers(
                expiry,
                response.Headers.ETag?.ToString() ?? (valid ? meta?.ETag : null),
                response.Content.Headers.LastModified ?? (valid ? meta?.Modified : null)
            );
            byte[]? bytes = null;
            if (!valid)
            {
                bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length < 8 || bytes[0] != 137 || bytes[1] != 80)
                    throw new InvalidDataException("Tile server returned an invalid PNG.");
                using var input = new MemoryStream(bytes);
                var bitmap = new Bitmap(input);
                cached?.Dispose();
                cached = bitmap;
            }
            if (directives?.NoStore != true)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    if (bytes != null)
                        AtomicWrite(path, bytes);
                    AtomicWrite(path + ".json", JsonSerializer.SerializeToUtf8Bytes(info));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Trace.WriteLine(ex.Message);
                }
            }
            return new(cached!, expiry);
        }
        catch
        {
            cached?.Dispose();
            throw;
        }
    }

    internal sealed class TileFailure(HttpResponseMessage response)
        : HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}")
    {
        internal DateTimeOffset RetryAt { get; } = MapRequests.Backoff(response, DateTimeOffset.UtcNow);
    }

    static void AtomicWrite(string path, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
