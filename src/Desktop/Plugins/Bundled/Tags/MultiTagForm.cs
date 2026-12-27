using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

internal sealed class MultiTagForm : StackPanel
{
    readonly Editor editor;
    readonly string origin;
    readonly TagSelection group;
    readonly IReadOnlyList<Key> keys;
    readonly Dictionary<string, string?> changes = new();
    readonly TextBlock warning = Note("");
    readonly Button apply;
    readonly Button discard;
    readonly TextBox additions = Field("key=value");
    readonly Shortcut enter;
    internal bool Dirty => changes.Count > 0 || !string.IsNullOrWhiteSpace(additions.Text);

    internal MultiTagForm(Editor editor, string origin, Shortcut enter)
    {
        this.editor = editor;
        this.origin = origin;
        this.enter = enter;
        keys = editor.Selection;
        group = new(editor.Doc, keys);
        Spacing = 10;
        Children.Add(SelectionList());
        Children.Add(Rule());
        var shared = group.Fields.Values.Count(f => f.Shared(keys.Count) != null);
        Children.Add(
            Columns(
                "*,Auto",
                Section($"Tags ({group.Fields.Count:N0})"),
                T(
                    $"{shared:N0} shared   ·   {group.Fields.Count - shared:N0} mixed",
                    UiMetrics.SmallFont,
                    Palette.Muted
                )
            )
        );
        apply = Btn($"Apply to {keys.Count:N0}", Apply, accent: true);
        discard = Btn("Discard", editor.RefreshInspector, flat: true);
        warning.Foreground = Palette.Warn;

        var rows = Col(6);
        Children.Add(rows);
        var fields = group
            .Fields.OrderByDescending(pair => pair.Value.Present)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToArray();
        int shown = 0;
        var more = Btn("Show more tags", null, flat: true);
        void ShowMore()
        {
            var end = Math.Min(shown + 12, fields.Length);
            while (shown < end)
            {
                var field = fields[shown++];
                rows.Children.Add(TagRow(field.Key, field.Value));
            }
            more.IsVisible = shown < fields.Length;
        }
        more.Click += (_, _) => ShowMore();
        ShowMore();
        Children.Add(more);
        Children.Add(Section("Add tags"));
        additions.AcceptsReturn = true;
        additions.MinHeight = 64;
        additions.MaxHeight = 160;
        additions.VerticalContentAlignment = VerticalAlignment.Top;
        additions.TextChanging += (_, _) => Changed();
        Children.Add(additions);
        Children.Add(Note("Only changed tags apply to the whole selection."));
        Children.Add(warning);
        Children.Add(Row(8, apply, discard));
        Changed();
    }

    Control SelectionList()
    {
        var list = Col(3);
        var button = Btn("", null, tip: "Show or hide selected features", flat: true);
        button.HorizontalAlignment = button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(0, 3);
        var caption = T(group.Summary, UiMetrics.BodyFont, Palette.Text, true);
        var arrow = Icon("chevron", Palette.Mint, 16);
        button.Content = Columns("*,Auto", caption, arrow);
        var page = 0;
        const int size = 6;
        void Show()
        {
            list.Children.Clear();
            var end = Math.Min(page + size, keys.Count);
            for (int i = page; i < end; i++)
            {
                var feature = group.Features[i];
                var key = feature.Key;
                var open = Btn(
                    "",
                    () =>
                    {
                        if (editor.ApplyPendingEdits())
                            editor.Select(key);
                    },
                    tip: $"Select only {key}",
                    flat: true
                );
                open.Content = Columns(
                    "*,Auto",
                    T(editor.Doc.Title(feature)),
                    T(key.ToString(), UiMetrics.SmallFont, Palette.Muted)
                );
                open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                open.Padding = new(0, 2, 6, 2);
                var remove = Btn(
                    "",
                    () =>
                    {
                        if (editor.ApplyPendingEdits())
                            editor.SelectMany(keys.Where(k => k != key));
                    },
                    "close",
                    $"Remove {key} from selection",
                    flat: true
                );
                list.Children.Add(Columns("*,Auto", open, remove));
            }
            if (keys.Count <= size)
                return;
            var previous = Btn(
                "Previous",
                () =>
                {
                    page -= size;
                    Show();
                },
                flat: true
            );
            var next = Btn(
                "Next",
                () =>
                {
                    page += size;
                    Show();
                },
                flat: true
            );
            previous.IsEnabled = page > 0;
            next.IsEnabled = end < keys.Count;
            list.Children.Add(
                Columns("Auto,*,Auto", previous, T($"{page + 1:N0}–{end:N0} of {keys.Count:N0}"), next)
            );
        }
        list.IsVisible = false;
        button.Click += (_, _) =>
        {
            list.IsVisible = !list.IsVisible;
            arrow.RenderTransform = new Avalonia.Media.RotateTransform(list.IsVisible ? 180 : 0);
            if (list.IsVisible)
                Show();
        };
        return Col(2, button, list);
    }

    Control TagRow(string key, TagSelection.Field field)
    {
        var shared = field.Shared(keys.Count);
        var input = Field("Multiple values", shared ?? "");
        var label = T(key);
        ToolTip.SetTip(label, key);
        ToolTip.SetTip(input, key);
        var caption = Col(0, label);
        caption.VerticalAlignment = VerticalAlignment.Center;
        if (field.Present < keys.Count)
            caption.Children.Add(
                T($"{field.Present:N0} of {keys.Count:N0}", UiMetrics.SmallFont, Palette.Muted)
            );
        if (shared == null)
        {
            var choices = Btn("", null, "chevron", "Use an existing value for all", flat: true);
            choices.Padding = new(4, 0);
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            FlyoutBase.SetAttachedFlyout(input, menu);
            choices.Click += (_, _) =>
            {
                // MenuFlyout builds its presenter before Opening. Supply the choices first.
                if (menu.Items.Count == 0)
                    Populate();
                FlyoutBase.ShowAttachedFlyout(input);
            };
            void Populate()
            {
                var values = group
                    .Features.Select(f => f.Tags.GetValueOrDefault(key))
                    .OfType<string>()
                    .CountBy(v => v)
                    .OrderByDescending(g => g.Value)
                    .Take(12);
                foreach (var value in values)
                {
                    var text = T(value.Key);
                    text.MaxWidth = 240;
                    var option = new MenuItem { Header = Row(12, text, Note(value.Value.ToString("N0"))) };
                    ToolTip.SetTip(option, value.Key);
                    option.Click += (_, _) => input.Text = value.Key;
                    menu.Items.Add(option);
                }
            }
            input.InnerRightContent = choices;
        }
        void Edit()
        {
            var text = input.Text ?? "";
            if (text == (shared ?? ""))
                changes.Remove(key);
            else
                changes[key] = text;
            Changed();
        }
        input.TextChanging += (_, _) => Edit();
        input.AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (enter.Matches(e))
                {
                    e.Handled = true;
                    Apply();
                }
            },
            RoutingStrategies.Tunnel
        );
        var remove = Btn("", null, "close", $"Remove {key} from all", flat: true);
        var restore = Btn("", null, "undo", $"Restore {key}", flat: true);
        restore.IsVisible = false;
        remove.Click += (_, _) =>
        {
            changes[key] = null;
            remove.IsVisible = input.IsEnabled = false;
            restore.IsVisible = true;
            label.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
            Changed();
        };
        restore.Click += (_, _) =>
        {
            restore.IsVisible = false;
            remove.IsVisible = input.IsEnabled = true;
            label.TextDecorations = null;
            Edit();
        };
        var row = Columns("2*,3*,Auto", caption, input, Row(0, remove, restore));
        row.ColumnSpacing = 5;
        return row;
    }

    void Changed()
    {
        apply.IsEnabled = discard.IsEnabled = Dirty;
        warning.IsVisible = false;
    }

    void Warn(string message)
    {
        warning.Text = message;
        warning.IsVisible = true;
        warning.BringIntoView();
    }

    internal void RequestDecision() => Warn("Apply or discard the group edits before continuing.");

    void Apply()
    {
        if (!Dirty || editor.IsBusy || keys != editor.Selection)
            return;
        var error = TagText.Parse(additions.Text ?? "", out var added);
        if (error != null)
        {
            Warn(error);
            return;
        }
        var patch = new Dictionary<string, string?>(changes);
        foreach (var (key, value) in added)
        {
            if (group.Fields.ContainsKey(key))
            {
                Warn($"Use the existing {key} row to change its value.");
                return;
            }
            patch.Add(key, value);
        }
        foreach (var (key, value) in changes)
        {
            if (value != null && (string.IsNullOrWhiteSpace(value) || value.Length > Osm.MaxTagLength))
            {
                Warn($"Enter a value up to {Osm.MaxTagLength} characters for {key}, or use × to remove it.");
                return;
            }
        }
        try
        {
            group.Commit(editor.Doc, patch, origin);
        }
        catch (InvalidOperationException ex)
        {
            Warn(ex.Message);
            return;
        }
        editor.RefreshDocument();
        editor.RefreshInspector();
        editor.Surface.Focus();
    }
}
