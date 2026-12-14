using System.Net;

namespace AtlasForge.Core;

public static class Network
{
    public static HttpClient Create()
    {
        var client = new HttpClient(
            new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                MaxConnectionsPerServer = DownloadLimits.ParallelRequests,
            }
        )
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Timeout = TimeSpan.FromSeconds(DownloadLimits.TimeoutSeconds),
            MaxResponseContentBufferSize = DownloadLimits.MaxResponseBytes,
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "AtlasForge/0.5 (Windows and Linux OpenStreetMap desktop editor)"
        );
        return client;
    }
}
