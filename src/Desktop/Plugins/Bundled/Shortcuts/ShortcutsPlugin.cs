using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

/// <summary>Adds the Keybinds page to Settings.</summary>
public sealed class ShortcutsPlugin : IAtlasPlugin
{
    /// <summary>Close the settings dialog.</summary>
    readonly Shortcut CloseSettings = new(
        nameof(CloseSettings),
        "Settings",
        "Close settings",
        ShortcutScope.Settings,
        [new(Avalonia.Input.Key.Escape)]
    );

    Action? refreshKeys;
    Editor editor = null!;
    internal KeybindStore store = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.ContributionsChanged, _ =>
        {
            if (!keybindLoadFailed)
                keybindLoadFailed = !store.Refresh();
            refreshKeys?.Invoke();
        });
        p.Command(CloseSettings, e => e.CloseSettings());
        p.On(EditorEvent.Ready, e => e.UseDefaultSettingsEscape = false);
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            store = new(e.Shortcuts);
            if (!PluginHost.Args.Contains("--smoke"))
                keybindLoadFailed = !store.Load(keybindPath);
        });
        p.Settings("keys", "Keybinds", _ => ShortcutList(), 30, "help");
    }

    /// <summary>Combines editable keyboard shortcuts with a list of mouse gestures.</summary>
    Control ShortcutList()
    {
        var list = Col(9);
        void Entry(string name, string keys) =>
            list.Children.Add(Columns("*,Auto", T(name), T(keys, UiMetrics.SmallFont, Mint, true)));
        list.Children.Add(KeyboardControls());
        var gestures = editor.Gestures.ToList();
        if (gestures.Count > 0)
            list.Children.Add(Section("Mouse"));
        foreach (var (action, gesture) in gestures)
            Entry(action, gesture);
        return list;
    }

    /// <summary>Shows a warning when the editor falls back to default shortcuts.</summary>
    bool keybindLoadFailed;

    /// <summary>File used to load and save custom keyboard shortcuts.</summary>
    internal string keybindPath = KeybindStore.FilePath;

    /// <summary>Lists registered shortcuts with controls to change or reset them.</summary>
    Control KeyboardControls()
    {
        var list = Col(8);
        var note = Note("Click a shortcut to change it. Each alternate key can be edited separately.");
        var error = Note("Saved keybinds could not be loaded. Defaults are active.");
        error.Foreground = Warn;
        var rows = Col(6);
        Button resetAll = null!;
        resetAll = Btn("Reset all", () => ChangeShortcut(null), "undo", "Restore all default keybinds");
        list.Children.Add(Columns("*,Auto", note, resetAll));
        list.Children.Add(error);
        list.Children.Add(rows);

        void Refresh()
        {
            error.IsVisible = keybindLoadFailed;
            resetAll.IsEnabled = keybindLoadFailed || editor.Shortcuts.Any(a => a.Modified);
            rows.Children.Clear();
            foreach (var group in editor.Shortcuts.GroupBy(a => a.Section))
            {
                rows.Children.Add(Section(group.Key));
                foreach (var action in group)
                {
                    var conflict = editor.Shortcuts.FirstOrDefault(other =>
                        other != action
                        && other.Scope.Overlaps(action.Scope)
                        && other.Gestures.Intersect(action.Gestures).Any()
                    );
                    var name = Note(
                        conflict == null ? action.Name : $"{action.Name} (conflicts with {conflict.Name})"
                    );
                    name.Foreground = conflict == null ? Palette.Text : Warn;
                    var keys = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
                    foreach (var (gesture, index) in action.Gestures.Select((key, i) => (key, i)))
                    {
                        var button = Btn(
                            gesture.ToString(),
                            () => ChangeShortcut(action, index),
                            tip: $"Change {action.Name} · Default {action.Defaults[index]}"
                        );
                        button.Margin = new(2);
                        if (gesture != action.Defaults[index])
                            button.Background = ActiveTool;
                        keys.Children.Add(button);
                    }
                    var reset = Btn(
                        "",
                        () => ChangeShortcut(action),
                        "undo",
                        $"Reset {action.Name}",
                        flat: true
                    );
                    reset.IsEnabled = action.Modified;
                    rows.Children.Add(Columns("1*,1.25*,Auto", name, keys, reset));
                }
                rows.Children.Add(Rule());
            }
        }

        async void ChangeShortcut(Shortcut? action, int? slot = null)
        {
            if (TopLevel.GetTopLevel(list) is not Window owner)
                return;
            var dialog = ShortcutDialog(action, slot);
            if (await dialog.ShowDialog<bool>(owner))
            {
                keybindLoadFailed = false;
                Refresh();
            }
        }
        refreshKeys = Refresh;
        Refresh();
        return list;
    }

    /// <summary>Checks for conflicting keys before saving a shortcut change.</summary>
    /// <param name="action">Shortcut to edit. Null resets all shortcuts.</param>
    /// <param name="slot">Index of the key combination to change. Null resets the chosen shortcut.</param>
    internal Window ShortcutDialog(Shortcut? action, int? slot)
    {
        var dialog = new Window
        {
            Title = action?.Name ?? "Reset all keybinds",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Palette.Panel,
        };
        var proposal = action?.Gestures.ToArray();
        var warning = Note("");
        warning.Foreground = Warn;
        var apply = Btn(slot.HasValue ? "Save" : "Reset", SaveChange, "check", accent: true);
        var cancel = Btn("Cancel", dialog.Close);
        dialog.Opened += (_, _) => cancel.Focus();
        var buttons = Row(8, cancel, apply);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var content = Col(14, T(dialog.Title!, UiMetrics.TitleFont, Palette.Text, true));
        content.Margin = new(22);
        dialog.Content = content;

        void Validate(string? message)
        {
            warning.Text = message;
            warning.IsVisible = message != null;
            apply.IsEnabled = message == null;
        }

        void SaveChange()
        {
            if (store.Save(keybindPath, action, proposal) is { } problem)
            {
                warning.Text = problem;
                warning.IsVisible = true;
                return;
            }
            dialog.Close(true);
        }

        if (action != null && slot is int index)
        {
            var preview = T(action.Gestures[index].ToString(), 18, Mint, true);
            preview.HorizontalAlignment = HorizontalAlignment.Center;
            content.Children.Add(
                Note("Press the new shortcut, then click Save. Esc and Enter can also be assigned.")
            );
            content.Children.Add(Card(preview, Base, 16));
            apply.IsEnabled = false;
            dialog.AddHandler(
                InputElement.KeyDownEvent,
                (_, e) =>
                {
                    e.Handled = true;
                    var chord = new Chord(e.Key, e.KeyModifiers);
                    if (!chord.IsValid)
                        return;
                    proposal![index] = chord;
                    preview.Text = chord.ToString();
                    Validate(store.Warning(action, proposal));
                    if (chord == action.Gestures[index])
                        apply.IsEnabled = false;
                },
                RoutingStrategies.Tunnel
            );
        }
        else
        {
            proposal = null;
            content.Children.Add(
                Note(
                    action == null
                        ? "Restore default shortcuts for all active plugins? Disabled plugins keep their saved shortcuts."
                        : $"Restore the default shortcut for this action?  {string.Join(" / ", action.Defaults)}"
                )
            );
            Validate(action == null ? null : store.Warning(action, action.Defaults));
        }
        content.Children.Add(warning);
        content.Children.Add(buttons);
        return dialog;
    }
}
