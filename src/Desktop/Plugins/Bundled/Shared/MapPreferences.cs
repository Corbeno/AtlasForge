using System.Text.Json;

namespace AtlasForge;

internal sealed record EditorPreferences(bool Labels = true, bool Nodes = true, bool Snap = true)
{
    public static string FilePath =>
        Path.Combine(Path.GetDirectoryName(MapView.FilePath)!, "preferences.json");

    public static EditorPreferences Load(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length <= 4096)
                return JsonSerializer.Deserialize<EditorPreferences>(File.ReadAllBytes(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Program.Log("Could not load editor preferences. " + ex.Message);
        }
        return new();
    }

    public string? Save(string path) => PreferenceFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(this));
}

/// <summary>Shares the existing preferences file between the display and drawing plugins.</summary>
internal sealed class MapPreferences
{
    internal string? Path = Program.Args.Contains("--smoke") ? null : EditorPreferences.FilePath;
    EditorPreferences? current;
    public EditorPreferences Current => current ??= Path == null ? new() : EditorPreferences.Load(Path);

    public void Save(Editor editor, EditorPreferences value)
    {
        current = value;
        if (Path != null && value.Save(Path) is string error)
            editor.Status("Could not save preferences. " + error);
    }
}
