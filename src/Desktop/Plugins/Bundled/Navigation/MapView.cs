using System.Text.Json;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>Saved center in degrees and zoom level.</summary>
public sealed record MapView(double Latitude, double Longitude, double Zoom)
{
    public Point Center() => Mercator.Project(Latitude, Longitude);

    public static MapView From(Camera camera) =>
        new(Mercator.Lat(camera.Center.Y), Mercator.Lon(camera.Center.X), camera.Zoom);

    public static string FilePath => Path.Combine(PluginHost.DataRoot, "view.json");

    /// <summary>Read a saved view. Returns null for a missing, unreadable or invalid file.</summary>
    public static MapView? Read(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4096)
                return null;
            using var data = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = data.RootElement;
            if (
                root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(nameof(Latitude), out _)
                || !root.TryGetProperty(nameof(Longitude), out _)
            )
                return null;
            return
                root.Deserialize<MapView>()
                    is {
                        Latitude: >= -MapDefaults.LatitudeLimit and <= MapDefaults.LatitudeLimit,
                        Longitude: >= -180 and <= 180,
                        Zoom: > 0 and <= MapDefaults.MaxZoom
                    } view
                ? view
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Save the view to a full file path. Returns false on a file or permission error.</summary>
    public bool Save(string path)
    {
        var error = PreferenceFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(this));
        if (error != null)
            System.Diagnostics.Trace.WriteLine("Could not remember the map view. " + error);
        return error == null;
    }
}
