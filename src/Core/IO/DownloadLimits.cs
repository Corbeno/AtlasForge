namespace AtlasForge.Core;

/// <summary>Limits used when requesting live map data.</summary>
public static class DownloadLimits
{
    /// <summary>Maximum simultaneous map requests.</summary>
    public const int ParallelRequests = 2;

    /// <summary>Time allowed per HTTP request in seconds.</summary>
    public const int TimeoutSeconds = 35;

    /// <summary>Maximum buffered response size in bytes.</summary>
    public const int MaxResponseBytes = 64_000_000;

    /// <summary>Milliseconds to wait after the last camera movement before loading editable data.</summary>
    public const int ScheduleDelayMs = 350;

    /// <summary>Maximum number of times a large map request can be split into smaller regions.</summary>
    public const int MaxSubdivisionDepth = 2;
}
