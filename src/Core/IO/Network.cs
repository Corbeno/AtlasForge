using System.Net;

namespace AtlasForge.Core;

/// <summary>HTTP settings shared by AtlasForge downloaders.</summary>
public static class Network
{
    /// <summary>Create a client with the editor's user agent, decompression and request limits. Reuse and dispose the client you create.</summary>
    /// <param name="maxConnectionsPerServer">Connection limit for this provider. Limit concurrent requests separately for HTTP/2.</param>
    public static HttpClient Create(int maxConnectionsPerServer = DownloadLimits.ParallelRequests)
    {
        var client = new HttpClient(
            new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                MaxConnectionsPerServer = maxConnectionsPerServer,
            }
        )
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Timeout = TimeSpan.FromSeconds(DownloadLimits.TimeoutSeconds),
            MaxResponseContentBufferSize = DownloadLimits.MaxResponseBytes,
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"AtlasForge/{System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.6.0"} (Windows and Linux OpenStreetMap desktop editor)"
        );
        return client;
    }
}
