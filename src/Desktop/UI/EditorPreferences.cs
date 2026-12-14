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

internal static class PreferenceFile
{
    public static string? Write(string path, byte[] data)
    {
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}
