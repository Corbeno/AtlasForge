using System.Text.Json;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>A saved camera location and zoom level.</summary>
/// <param name="Latitude">Degrees north of the equator.</param>
/// <param name="Longitude">Degrees east of Greenwich.</param>
/// <param name="Zoom">Camera zoom level.</param>
public sealed record MapView(double Latitude, double Longitude, double Zoom)
{
    /// <summary>Project the saved center into world coordinates.</summary>
    public Point Center() => Mercator.Project(Latitude, Longitude);

    /// <summary>Capture the camera's current position and zoom.</summary>
    public static MapView From(Camera camera) =>
        new(Mercator.Lat(camera.Center.Y), Mercator.Lon(camera.Center.X), camera.Zoom);

    /// <summary>Full path to the editor's remembered view in the local data directory.</summary>
    public static string FilePath =>
        Path.Combine(
            Environment.GetEnvironmentVariable("ATLASFORGE_DATA")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AtlasForge",
            "view.json"
        );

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
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(this));
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine("Could not remember the map view. " + e.Message);
            return false;
        }
    }
}
