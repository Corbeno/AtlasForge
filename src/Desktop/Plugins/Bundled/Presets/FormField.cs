using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

// A form row is backed by a real OSM key. Multi-key fields expand into independent rows.
/// <summary>An editable OSM key and its preset field metadata.</summary>
public record FormField(PresetField Field, string Key, string Label, bool Extra, bool Boolean)
{
    /// <inheritdoc/>
    public override string ToString() => Label + "   ·   " + Key;

    /// <summary>Values offered by the picker.</summary>
    public IEnumerable<string> Options =>
        Boolean || Field.Type is "check" or "defaultCheck"
            ? new[] { "yes", "no" }
            : Field.Options.Where(s => s != "undefined");

    /// <summary>Expand the preset into editable rows.</summary>
    public static IEnumerable<FormField> For(PresetCatalog catalog, TagPreset p, string geometry, Tags values)
    {
        var seen = new HashSet<string>();
        foreach (var id in p.Fields.Concat(p.More))
        {
            var f = catalog.Fields[id];
            if (!f.Supports(geometry))
                continue;
            var keys = new List<string>();
            bool multi = f.Type == "multiCombo";
            if (multi)
            {
                keys.AddRange(f.Options.Select(o => f.Key + o));
                keys.AddRange(values.Keys.Where(k => k.StartsWith(f.Key, StringComparison.Ordinal)));
            }
            else if (f.Type == "address")
            {
                keys.AddRange(
                    new[] { "addr:housenumber", "addr:street", "addr:city", "addr:postcode" }.Where(
                        f.Keys.Contains
                    )
                );
                keys.AddRange(f.Keys);
            }
            else
            {
                if (f.Key != "")
                    keys.Add(f.Key);
                keys.AddRange(f.Keys);
            }
            int index = 0;
            foreach (var k in keys.Distinct())
            {
                if (k == "" || k.EndsWith(':') || k.Contains('*') || !seen.Add(k))
                    continue;
                bool extra =
                    !p.Fields.Contains(id)
                    || index++
                        >= (
                            f.Type == "address" ? 2
                            : multi ? 0
                            : 1
                        );
                string label =
                    k == f.Key ? f.Label
                    : multi ? f.Label + " · " + f.OptionName(k[f.Key.Length..])
                    : f.Type == "address" ? f.SubLabel(k)
                    : f.Label + " · " + f.SubLabel(k);
                yield return new(
                    f,
                    k,
                    label,
                    extra,
                    multi || f.Type == "structureRadio" || f.Key == "" && f.Type == "radio"
                );
            }
        }
    }
}

/// <summary>Avalonia controls for selecting preset field values.</summary>
public static class FieldControls
{
    /// <summary>Show a list of choices anchored to a control.</summary>
    public static void Choose<T>(
        Shortcut? choose,
        Control source,
        T[] items,
        Func<T, string> title,
        Action<T> pick
    )
        where T : class
    {
        var popup = new Flyout();
        var find = Field("Filter choices");
        var options = new ListBox
        {
            MaxHeight = 215,
            MinHeight = 40,
            Background = Brushes.Transparent,
            BorderThickness = new(0),
        };
        options.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        options.ItemTemplate = new FuncDataTemplate<T>(
            (x, _) =>
            {
                if (x is null)
                    return new Border();
                var t = Ui.T(title(x), 12.5);
                t.TextWrapping = TextWrapping.Wrap;
                return t;
            }
        );
        options.ItemsSource = items;
        find.TextChanged += (_, _) =>
            options.ItemsSource = items
                .Where(x => SchemaJson.Fold(title(x)).Contains(SchemaJson.Fold(find.Text ?? "")))
                .ToArray();
        void Select(T item)
        {
            popup.Hide();
            pick(item);
        }
        find.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if (
                    (choose?.Matches(e) ?? e.Key == Avalonia.Input.Key.Enter)
                    && options.Items.Cast<T>().FirstOrDefault() is { } item
                )
                {
                    e.Handled = true;
                    Select(item);
                }
            },
            RoutingStrategies.Tunnel
        );
        options.SelectionChanged += (_, _) =>
        {
            if (options.SelectedItem is T value)
                Select(value);
        };
        var body = Col(6, find, options);
        body.Width = 300;
        popup.Content = body;
        popup.Opened += (_, _) => find.Focus();
        popup.ShowAt(source);
    }

    /// <summary>Add a choice button to the field input.</summary>
    public static Control WithOptions(Shortcut? choose, FormField row, TextBox input)
    {
        var f = row.Field;
        var options = row.Options.ToArray();
        Control value = input;
        if (options.Length > 0)
        {
            Button menu = null!;
            menu = Btn(
                "",
                () =>
                    Choose(
                        choose,
                        menu,
                        options,
                        key => key,
                        key =>
                        {
                            if (f.Type is "semiCombo" or "manyCombo")
                            {
                                var parts = (input.Text ?? "")
                                    .Split(
                                        ';',
                                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                                    )
                                    .ToList();
                                if (!parts.Remove(key))
                                    parts.Add(key);
                                input.Text = string.Join(";", parts);
                            }
                            else
                                input.Text = key;
                            input.Focus();
                        }
                    ),
                "chevron",
                "Suggested values"
            );
            input.Margin = new(0, 0, 5, 0);
            value = Columns("*,Auto", input, menu);
        }
        return value;
    }
}
