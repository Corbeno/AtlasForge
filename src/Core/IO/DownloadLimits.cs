namespace AtlasForge.Core;

/// <summary>Limits used when requesting live map data.</summary>
public static class DownloadLimits
{
    /// <summary>Default connection limit per server.</summary>
    public const int ParallelRequests = 2;

    /// <summary>Time allowed per HTTP request in seconds.</summary>
    public const int TimeoutSeconds = 35;

    /// <summary>Maximum buffered response size in bytes.</summary>
    public const int MaxResponseBytes = 64_000_000;
}
