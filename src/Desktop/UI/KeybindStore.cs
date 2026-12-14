using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtlasForge;

internal static class KeybindStore
{
    public static string FilePath => Path.Combine(Path.GetDirectoryName(MapView.FilePath)!, "keybinds.json");
    static readonly JsonSerializerOptions json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // Validate the complete layout before installing it, including swaps and alternate keys.
    static string? Validate(Dictionary<string, Chord[]> overrides)
    {
        var used = new Dictionary<Chord, List<Shortcut>>();
        foreach (var action in Keybinds.All)
        {
            var keys = overrides.TryGetValue(action.Id, out var saved) ? saved : action.Defaults;
            if (keys == null || keys.Count != action.Defaults.Count)
                return $"Invalid shortcuts for {action.Name}.";
            foreach (var key in keys)
            {
                if (!key.IsValid)
                    return "Press a key with optional modifiers.";
                if (key.IsTypingKey && action.Scope is ShortcutScope.Tags or ShortcutScope.Presets)
                    return $"{key} is used for typing in text fields. Add Ctrl or Alt, or choose a different key.";
                if (!used.TryGetValue(key, out var actions))
                    used[key] = actions = new();
                var conflict = actions.FirstOrDefault(a => (a.Scope & action.Scope) != 0);
                if (conflict != null)
                    return conflict == action
                        ? $"{action.Name} already uses {key}."
                        : $"{key} conflicts with {conflict.Name} and {action.Name}. Choose another shortcut.";
                actions.Add(action);
            }
        }
        return null;
    }

    static void Apply(Dictionary<string, Chord[]> overrides)
    {
        foreach (var action in Keybinds.All)
            action.Set(overrides.TryGetValue(action.Id, out var keys) ? keys : action.Defaults);
    }

    public static bool Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                Apply(new());
                return true;
            }
            if (
                new FileInfo(path).Length <= 65536
                && JsonSerializer.Deserialize<Dictionary<string, Chord[]>>(File.ReadAllBytes(path), json)
                    is { } saved
                && Validate(saved) == null
            )
            {
                Apply(saved);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Program.Log(ex.Message);
        }
        Apply(new());
        return false;
    }

    static Dictionary<string, Chord[]> Changes(Shortcut? action, IReadOnlyList<Chord>? keys)
    {
        if (action == null)
            return new();
        var saved = Keybinds
            .All.Where(a => a.Modified && a != action)
            .ToDictionary(a => a.Id, a => a.Gestures.ToArray());
        if (keys != null && !keys.SequenceEqual(action.Defaults))
            saved[action.Id] = keys.ToArray();
        return saved;
    }

    public static string? Warning(Shortcut action, IReadOnlyList<Chord> keys) =>
        Validate(Changes(action, keys));

    public static string? Save(string path, Shortcut? action = null, IReadOnlyList<Chord>? keys = null)
    {
        var saved = Changes(action, keys);
        if (Validate(saved) is { } warning)
            return warning;
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(saved, json));
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Could not save keybinds. " + ex.Message;
        }
        Apply(saved);
        return null;
    }
}
