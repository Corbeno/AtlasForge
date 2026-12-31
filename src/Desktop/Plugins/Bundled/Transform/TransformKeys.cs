using Avalonia;
using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal sealed class TransformKeys
{
    static Shortcut Command(string id, string name, K key) =>
        new(id, "Geometry", name, ShortcutScope.Editing, [new(key)]);

    public readonly Shortcut ReflectLong = Command(nameof(ReflectLong), "Flip along long axis", K.T);
    public readonly Shortcut ReflectShort = Command(nameof(ReflectShort), "Flip along short axis", K.Y);
    public readonly Shortcut Move = Command(nameof(Move), "Move selection", K.M);
    public readonly Shortcut Rotate = Command(nameof(Rotate), "Rotate selection", K.R);

    public static IEnumerable<(Shortcut Key, Point Pixels)> Nudges()
    {
        (K Key, Point Step)[] directions =
        [
            (K.Up, new(0, -1)),
            (K.Down, new(0, 1)),
            (K.Left, new(-1, 0)),
            (K.Right, new(1, 0)),
        ];
        foreach (var (key, step) in directions)
            yield return (
                new($"Nudge{key}", "Transform", $"Nudge {key}", ShortcutScope.Editing, [new(key)]),
                step
            );
        foreach (var (key, step) in directions)
            yield return (
                new(
                    $"Nudge{key}More",
                    "Transform",
                    $"Nudge {key} more",
                    ShortcutScope.Editing,
                    [new(key, KeyModifiers.Alt)]
                ),
                step * 10
            );
    }

    public static IEnumerable<(Shortcut Key, double Factor)> ScaleFactors()
    {
        const KeyModifiers more = KeyModifiers.Shift | KeyModifiers.Alt;
        static Shortcut Scale(
            string id,
            string name,
            K key,
            K keypad,
            KeyModifiers mods = KeyModifiers.Shift
        ) => new(id, "Transform", name, ShortcutScope.Editing, [new(key, mods), new(keypad, mods)]);

        yield return (Scale("Grow", "Grow", K.OemPlus, K.Add), 1.01);
        yield return (Scale("Shrink", "Shrink", K.OemMinus, K.Subtract), 1 / 1.01);
        yield return (Scale("GrowMore", "Grow more", K.OemPlus, K.Add, more), 1.1);
        yield return (Scale("ShrinkMore", "Shrink more", K.OemMinus, K.Subtract, more), 1 / 1.1);
    }
}
