using System.Text.Json;

namespace AtlasForge;

/// <summary>Small editor preferences stored by key. Prefix new keys with your plugin ID.</summary>
public sealed class PluginPreferences
{
    internal string? Path;
    readonly Dictionary<string, JsonElement> values = new();

    internal PluginPreferences(string? path)
    {
        Path = path;
        if (path == null)
            return;
        try
        {
            if (File.Exists(path))
                values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllBytes(path))
                    ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            PluginHost.Log(ex.Message);
        }
    }

    /// <summary>Read a saved value, falling back when the key is missing or invalid.</summary>
    /// <typeparam name="T">Type matching the value saved by Set.</typeparam>
    /// <param name="key">Case-sensitive name shared across plugins. Prefix it with your plugin ID.</param>
    /// <param name="fallback">Default when the setting is absent, null or cannot be read as this type.</param>
    public T Get<T>(string key, T fallback)
    {
        if (!values.TryGetValue(key, out var value))
            return fallback;
        try
        {
            return value.Deserialize<T>() ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    /// <summary>Save one setting, preserving the other keys. Returns an error message on failure.</summary>
    /// <typeparam name="T">A JSON-serializable type.</typeparam>
    /// <param name="key">Use the same prefixed name when reading with Get.</param>
    /// <param name="value">New value to keep in memory and write to the preferences file.</param>
    /// <returns>Null on success or the file error. Use Editor.SetPreference to show errors automatically.</returns>
    public string? Set<T>(string key, T value)
    {
        values[key] = JsonSerializer.SerializeToElement(value);
        return Path == null ? null : PreferenceFile.Write(Path, JsonSerializer.SerializeToUtf8Bytes(values));
    }
}
