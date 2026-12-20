using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtlasForge;

internal sealed class KeybindStore(IEnumerable<Shortcut> shortcuts)
{
    public static string FilePath => Path.Combine(PluginHost.DataRoot, "keybinds.json");
    static readonly JsonSerializerOptions json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // Validate the complete layout before installing it, including swaps and alternate keys.
    string? Validate(Dictionary<string, Chord[]> overrides)
    {
        var used = new Dictionary<Chord, List<Shortcut>>();
        foreach (var action in shortcuts)
        {
            var keys = overrides.TryGetValue(action.Id, out var saved) ? saved : action.Defaults;
            if (keys == null || keys.Count < 1 || keys.Count > action.Defaults.Count)
                return $"Invalid shortcuts for {action.Name}.";
            foreach (var key in keys)
            {
                if (!key.IsValid)
                    return "Press a key with optional modifiers.";
                if (key.IsTypingKey && action.Scope.ProtectTyping)
                    return $"{key} is used for typing in text fields. Add Ctrl or Alt, or choose a different key.";
                if (!used.TryGetValue(key, out var actions))
                    used[key] = actions = new();
                // Two plugins may ship the same default. Keep unrelated bindings editable.
                var conflict = actions.FirstOrDefault(a =>
                    a.Scope.Overlaps(action.Scope)
                    && (a == action || !action.Defaults.Contains(key) || !a.Defaults.Contains(key))
                );
                if (conflict != null)
                    return conflict == action
                        ? $"{action.Name} already uses {key}."
                        : $"{key} conflicts with {conflict.Name} and {action.Name}. Choose another shortcut.";
                actions.Add(action);
            }
        }
        return null;
    }

    Dictionary<string, Chord[]> loaded = new();

    void Apply(Dictionary<string, Chord[]> overrides)
    {
        loaded = overrides;
        foreach (var action in shortcuts)
            action.Set(overrides.TryGetValue(action.Id, out var keys) ? keys : action.Defaults);
    }

    internal bool Refresh()
    {
        if (Validate(loaded) != null)
            return false;
        Apply(loaded);
        return true;
    }

    public bool Load(string path)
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
            PluginHost.Log(ex.Message);
        }
        Apply(new());
        return false;
    }

    Dictionary<string, Chord[]> Changes(Shortcut? action, IReadOnlyList<Chord>? keys)
    {
        var saved = new Dictionary<string, Chord[]>(loaded);
        foreach (var current in shortcuts)
            if (action != null && current != action && current.Modified)
                saved[current.Id] = current.Gestures.ToArray();
            else
                saved.Remove(current.Id);
        if (action != null && keys != null && !keys.SequenceEqual(action.Defaults))
            saved[action.Id] = keys.ToArray();
        return saved;
    }

    public string? Warning(Shortcut action, IReadOnlyList<Chord> keys) => Validate(Changes(action, keys));

    public string? Save(string path, Shortcut? action = null, IReadOnlyList<Chord>? keys = null)
    {
        var saved = Changes(action, keys);
        if (Validate(saved) is { } warning)
            return warning;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(saved, json);
        if (bytes.Length > 65536)
            return "Too many saved shortcuts. Reset unused bindings first.";
        if (PreferenceFile.Write(path, bytes) is { } error)
            return "Could not save keybinds. " + error;
        Apply(saved);
        return null;
    }
}
