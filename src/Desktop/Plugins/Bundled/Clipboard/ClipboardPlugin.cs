using Avalonia;
using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

/// <summary>Copy selected geometry across documents or duplicate it in place with a small offset.</summary>
public sealed class ClipboardPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        var pasteIcon = p.Icon("clipboard.paste", GetType().Assembly, "AtlasForge.Icons.paste.svg");
        var origin = p.Id;
        GeometryCopy? clipboard = null;
        p.On(EditorEvent.Closed, _ => clipboard = null);

        Shortcut copy = new(
            "Copy",
            "Geometry",
            "Copy selection",
            ShortcutScope.Editing,
            [new(K.C, KeyModifiers.Control)]
        );
        Shortcut paste = new(
            "Paste",
            "Geometry",
            "Paste at pointer",
            ShortcutScope.Editing,
            [new(K.V, KeyModifiers.Control)]
        );
        Shortcut duplicate = new(
            "editing.duplicate",
            "Geometry",
            "Duplicate",
            ShortcutScope.Editing,
            [new(K.D, KeyModifiers.Control | KeyModifiers.Shift)]
        );

        Add(copy, "Copy", 40, "copy");
        Add(paste, "Paste", 41, pasteIcon);
        Add(duplicate, "Duplicate", 42, null);

        void Add(Shortcut action, string label, int order, UiIcon? icon)
        {
            bool Available(Editor e)
            {
                var selection = e.RequireService<ISelectionEditor>("editing");
                return action == paste
                    ? clipboard != null && selection.CanEdit && selection.Current is null or { Relations: 0 }
                    : selection.Current is { Objects: true };
            }

            p.FeatureMenu(action.Id, label, Available, order, "Clipboard", icon, groupIcon: "copy");
            p.Command(action, e =>
            {
                if (!Available(e) || !e.ApplyPendingEdits() || !Available(e))
                    return;
                try
                {
                    var source = action == paste ? clipboard! : GeometryCopy.Capture(e.Doc, e.Selection);
                    if (action == copy)
                    {
                        clipboard = source;
                        return;
                    }
                    var target =
                        action == paste
                            ? e.Camera.World(e.Mouse)
                            : source.Center + new Point(16, 16) / e.Camera.Scale;
                    var selection = source.Paste(e.Doc, target, origin);
                    e.RefreshDocument();
                    e.SelectMany(selection);
                }
                catch (InvalidOperationException ex)
                {
                    _ = e.Alert(action.Name, ex.Message);
                }
            });
        }
    }
}
