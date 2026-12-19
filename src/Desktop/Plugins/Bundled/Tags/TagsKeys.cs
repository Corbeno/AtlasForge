using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class TagsKeys
{
    /// <summary>Apply changes from a tag field.</summary>
    public readonly Shortcut TagEnter = new(
        nameof(TagEnter),
        "Tag fields",
        "Apply tags from a field",
        ShortcutScope.TextInput,
        [new(K.Enter)]
    );

    /// <summary>Discard pending tag changes and focus the map.</summary>
    public readonly Shortcut Discard = new(
        nameof(Discard),
        "Tag fields",
        "Discard pending tag edits",
        ShortcutScope.TextInput,
        [new(K.Escape)]
    );
}
