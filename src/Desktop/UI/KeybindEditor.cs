using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    readonly TextBlock tagHint = Note("");
    bool keybindLoadFailed;
    string keybindPath = KeybindStore.FilePath;

    void UpdateTagHint() =>
        tagHint.Text =
            $"{Keybinds.TagEnter.Keys} applies a value. Changes also apply when switching features.";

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
            resetAll.IsEnabled = keybindLoadFailed || Keybinds.All.Any(a => a.Modified);
            rows.Children.Clear();
            foreach (var group in Keybinds.All.GroupBy(a => a.Section))
            {
                rows.Children.Add(Section(group.Key));
                foreach (var action in group)
                {
                    var name = Note(action.Name);
                    name.Foreground = Palette.Text;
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
                RefreshHint();
                UpdateTagHint();
            }
        }
        Refresh();
        return list;
    }

    Window ShortcutDialog(Shortcut? action, int? slot)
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
            if (KeybindStore.Save(keybindPath, action, proposal) is { } problem)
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
                KeyDownEvent,
                (_, e) =>
                {
                    e.Handled = true;
                    var chord = new Chord(e.Key, e.KeyModifiers);
                    if (!chord.IsValid)
                        return;
                    proposal![index] = chord;
                    preview.Text = chord.ToString();
                    Validate(KeybindStore.Warning(action, proposal));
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
                        ? "Restore every keyboard shortcut to its default? Your custom keybinds will be removed."
                        : $"Restore the default shortcut for this action?  {string.Join(" / ", action.Defaults)}"
                )
            );
            Validate(action == null ? null : KeybindStore.Warning(action, action.Defaults));
        }
        content.Children.Add(warning);
        content.Children.Add(buttons);
        return dialog;
    }
}
