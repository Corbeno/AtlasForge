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
using B = AtlasForge.Keybinds;
using Palette = AtlasForge.Theme;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

// A form row is backed by a real OSM key. Multi-key fields expand into independent rows.
record FormField(PresetField Field, string Key, string Label, bool Extra, bool Boolean)
{
    public override string ToString() => Label + "   ·   " + Key;

    public IEnumerable<string> Options =>
        Boolean || Field.Type is "check" or "defaultCheck"
            ? new[] { "yes", "no" }
            : Field.Options.Where(s => s != "undefined");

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

sealed class PresetPicker : Window
{
    readonly PresetCatalog catalog;
    readonly Feature feature;
    readonly string geometry;
    readonly TagPreset? previous;
    readonly TextBox query = Field("Search presets, brands or key=value");
    readonly ComboBox groups = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        MinHeight = UiMetrics.ControlHeight,
        FontSize = UiMetrics.BodyFont,
    };
    readonly ListBox list = new()
    {
        Background = Brushes.Transparent,
        BorderThickness = new(0),
        Padding = new(0),
    };
    readonly TextBlock count = T("", UiMetrics.SmallFont, Muted);
    readonly TextBlock summary = T("", UiMetrics.SmallFont, Muted);
    readonly StackPanel form = Col(12);
    readonly ScrollViewer scroll;
    readonly Button apply;
    readonly Dictionary<string, Tags> drafts = new();
    readonly Dictionary<string, HashSet<string>> extras = new();
    readonly List<string?> groupIds = [null];
    StackPanel diff = Col(5);
    readonly Dictionary<string, TextBox> inputs = new();
    TagPreset? current;
    Tags draft = new();
    bool searching;

    public PresetPicker(
        PresetCatalog catalog,
        Feature feature,
        string geometry,
        TagPreset? previous,
        string? initial = null
    )
    {
        this.catalog = catalog;
        this.feature = feature;
        this.geometry = geometry;
        this.previous = previous;
        Title = "Feature presets  —  AtlasForge";
        Width = 900;
        Height = 690;
        MinWidth = 730;
        MinHeight = 480;
        Background = Palette.Panel;
        Foreground = Palette.Text;
        FontSize = UiMetrics.BodyFont;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var header = Columns(
            "*,Auto",
            Row(
                10,
                Icon("tag", Mint, 22),
                T("Feature presets", 19, Palette.Text, true),
                Card(T(geometry.ToUpperInvariant(), UiMetrics.CaptionFont, Mint, true), Base, 6, 5)
            ),
            T(
                $"iD schema  {catalog.Version}    ·    {catalog.Brands.All.Length:N0} brands",
                UiMetrics.SmallFont,
                Muted
            )
        );
        header.Margin = new(20, 15);
        var groupNames = new List<string> { "All presets" };
        if (catalog.Brands.For(geometry).Length > 0)
        {
            groupNames.Add("Brands");
            groupIds.Add(BrandIndex.Group);
        }
        foreach (var (id, cat) in catalog.Categories.OrderBy(k => k.Value.Name))
            if (
                cat.Members.Any(m =>
                    catalog.Presets.TryGetValue(m, out var p) && p.Geometry.Contains(geometry) && p.Searchable
                )
            )
            {
                groupNames.Add(cat.Name);
                groupIds.Add(id);
            }
        groups.ItemsSource = groupNames;
        groups.SelectedIndex = 0;
        var filters = Col(10, query, groups, count);
        filters.Margin = new(14, 16, 14, 9);
        list.ItemTemplate = new FuncDataTemplate<TagPreset>(
            (item, _) =>
            {
                if (item is null)
                    return new Border();
                var title = T(item.Name, UiMetrics.BodyFont, Palette.Text, true);
                Control row =
                    item.Parent == null ? title : Columns("*,Auto", title, T("BRAND", 10.5, Mint, true));
                var stack = Col(3, row, T(item.Summary, 11.5, Muted));
                stack.Margin = new(2, 3);
                ToolTip.SetTip(stack, item.Id + (item.Region == "" ? "" : "   ·   " + item.Region));
                return stack;
            }
        );
        list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        var left = new Grid { RowDefinitions = new("Auto,*"), Background = Base };
        Grid.SetRow(list, 1);
        left.Children.Add(filters);
        left.Children.Add(list);
        form.Margin = new(21, 17, 21, 22);
        scroll = new ScrollViewer
        {
            Content = form,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var body = Columns("0.86*,1,1.14*", left, new Border { Background = Edge }, scroll);
        apply = Btn("Apply preset", Accept, "check", B.Accept, true);
        var bottom = Columns("*,Auto", summary, Row(9, Btn("Cancel", () => Close()), apply));
        bottom.Margin = new(18, 12);
        var root = new Grid { RowDefinitions = new("Auto,1,*,1,Auto"), Background = Palette.Panel };
        Control[] elements =
        [
            header,
            new Border { Background = Edge },
            body,
            new Border { Background = Edge },
            bottom,
        ];
        for (int i = 0; i < elements.Length; i++)
        {
            Grid.SetRow(elements[i], i);
            root.Children.Add(elements[i]);
        }
        Content = root;
        query.TextChanged += (_, _) => Search();
        groups.SelectionChanged += (_, _) => Search();
        list.SelectionChanged += (_, _) =>
        {
            if (!searching)
                Display(list.SelectedItem as TagPreset);
        };
        query.AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if ((B.Previous.Matches(e) || B.Next.Matches(e)) && list.ItemCount > 0)
                {
                    list.SelectedIndex = Math.Clamp(
                        list.SelectedIndex + (B.Previous.Matches(e) ? -1 : 1),
                        0,
                        list.ItemCount - 1
                    );
                    list.ScrollIntoView(list.SelectedIndex);
                    e.Handled = true;
                }
                if (B.Choose.Matches(e))
                {
                    if (inputs.Values.FirstOrDefault() is { } input)
                        input.Focus();
                    else
                        apply.Focus();
                    e.Handled = true;
                }
            },
            RoutingStrategies.Tunnel
        );
        AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (B.ClosePicker.Matches(e))
                    Close();
                else if (B.Accept.Matches(e))
                    Accept();
                else if (B.Find.Matches(e))
                {
                    query.Focus();
                    query.SelectAll();
                }
                else
                    return;
                e.Handled = true;
            },
            RoutingStrategies.Tunnel
        );
        Opened += (_, _) =>
        {
            Search(initial ?? previous?.Id);
            query.Focus();
        };
    }

    void Search(string? preferred = null)
    {
        var results = catalog.Search(
            geometry,
            query.Text ?? "",
            groupIds[Math.Max(groups.SelectedIndex, 0)],
            feature.Get("addr:country"),
            previous
        );
        if (
            previous is { Searchable: false } or { Parent: not null }
            && groups.SelectedIndex == 0
            && string.IsNullOrWhiteSpace(query.Text)
        )
            results = [previous, .. results];
        count.Text =
            $"{results.Length:N0} matches"
            + (
                groups.SelectedIndex == 0
                && string.IsNullOrWhiteSpace(query.Text)
                && catalog.Brands.For(geometry).Length > 0
                    ? "   ·   Type to find brands"
                    : ""
            );
        searching = true;
        list.ItemsSource = results;
        var match = preferred == null ? null : results.FirstOrDefault(p => p.Id == preferred);
        list.SelectedItem = match ?? results.FirstOrDefault();
        if (list.SelectedIndex >= 0)
            list.ScrollIntoView(list.SelectedIndex);
        searching = false;
        Display(list.SelectedItem as TagPreset);
    }

    void Display(TagPreset? preset)
    {
        current = preset;
        form.Children.Clear();
        diff = Col(5);
        inputs.Clear();
        scroll.Offset = default;
        if (preset == null)
        {
            apply.IsEnabled = false;
            summary.Text = "";
            form.Children.Add(
                Note("No matching preset for this geometry. Try another name, tag or category.")
            );
            return;
        }
        if (!drafts.TryGetValue(preset.Id, out var saved))
        {
            saved = catalog.Change(feature, geometry, previous, preset);
            drafts[preset.Id] = saved;
            extras[preset.Id] = new();
        }
        draft = saved;
        var headline = T(preset.Name, 20, Palette.Text, true);
        headline.TextWrapping = TextWrapping.Wrap;
        var subtitle = preset.BrandType is { } kind ? kind + "   ·   Name Suggestion Index" : preset.Id;
        form.Children.Add(Col(4, headline, T(subtitle, UiMetrics.SmallFont, Mint)));
        if (preset.Region != "")
        {
            var region = T(preset.Region, UiMetrics.SmallFont, Warn);
            region.TextWrapping = TextWrapping.Wrap;
            form.Children.Add(region);
        }
        form.Children.Add(Card(Col(8, Section("Tag changes"), diff), Base, 12, 8));
        form.Children.Add(Section("Fields"));
        foreach (var field in FormField.For(catalog, preset, geometry, draft))
        {
            if (
                extras[preset.Id].Contains(field.Key)
                || draft.ContainsKey(field.Key)
                || (!field.Extra && field.Field.Eligible(draft) && field.Field.Region == "")
            )
                AddInput(field);
        }
        var add = Btn("Add field", More, "plus");
        if (!FormField.For(catalog, preset, geometry, draft).Any(f => !inputs.ContainsKey(f.Key)))
            add.IsEnabled = false;
        form.Children.Add(add);
        UpdateDiff();
    }

    void More()
    {
        if (current == null || form.Children.LastOrDefault() is not Button button)
            return;
        var fields = FormField
            .For(catalog, current, geometry, draft)
            .Where(x => !inputs.ContainsKey(x.Key))
            .OrderByDescending(x => x.Field.Eligible(draft))
            .ThenBy(x => x.Label)
            .ToArray();
        Choose(
            button,
            fields,
            x => x.ToString() + (x.Field.Region == "" ? "" : " · " + x.Field.Region),
            field =>
            {
                extras[current.Id].Add(field.Key);
                Display(current);
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        if (inputs.TryGetValue(field.Key, out var entry))
                        {
                            entry.Focus();
                            entry.BringIntoView();
                        }
                    },
                    DispatcherPriority.Loaded
                );
            }
        );
    }

    static void Choose<T>(Control source, T[] items, Func<T, string> title, Action<T> pick)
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
            KeyDownEvent,
            (_, e) =>
            {
                if (B.Choose.Matches(e) && options.Items.Cast<T>().FirstOrDefault() is { } item)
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

    void AddInput(FormField row)
    {
        var f = row.Field;
        var input = Field(f.Hint != "" ? f.Hint : row.Key, draft.GetValueOrDefault(row.Key, ""));
        inputs[row.Key] = input;
        var target = draft;
        input.TextChanging += (_, _) =>
        {
            var next = input.Text?.Trim() ?? "";
            if (next.Length == 0)
                target.Remove(row.Key);
            else
                target[row.Key] = next;
            if (target == draft)
                UpdateDiff();
        };
        var options = row.Options.ToArray();
        Control value = input;
        if (options.Length > 0)
        {
            Button menu = null!;
            menu = Btn(
                "",
                () =>
                    Choose(
                        menu,
                        options,
                        key =>
                        {
                            var name = row.Boolean ? key : f.OptionName(key);
                            return name == key ? key : name + "   ·   " + key;
                        },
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
        var label = T(row.Label, 12.5, Palette.Text, true);
        ToolTip.SetTip(label, row.Key + "   ·   " + f.Id);
        var legend = Columns("*,Auto", label, T(row.Key, UiMetrics.CaptionFont, Muted));
        form.Children.Add(Col(4, legend, value));
    }

    void UpdateDiff()
    {
        diff.Children.Clear();
        int changed = 0;
        void Line(string text, IBrush brush)
        {
            changed++;
            var item = T(text, 12, brush);
            item.TextWrapping = TextWrapping.Wrap;
            diff.Children.Add(item);
        }
        foreach (var (k, v) in feature.Tags)
            if (!draft.ContainsKey(k))
                Line($"−  {k}={v}", Warn);
        foreach (var (k, v) in draft)
            if (!feature.Tags.TryGetValue(k, out var original))
                Line($"+  {k}={v}", Mint);
            else if (original != v)
                Line($"~  {k}   {original}  →  {v}", Mint);
        if (changed == 0)
            diff.Children.Add(T("No changes yet", UiMetrics.SmallFont, Muted));
        var invalid = draft.Any(pair =>
            feature.Get(pair.Key) != pair.Value
            && (
                pair.Key.Length > MapDefaults.MaxTagLength
                || pair.Value.Length > MapDefaults.MaxTagLength
                || pair.Value == "*"
            )
        );
        apply.IsEnabled = changed != 0 && !invalid;
        summary.Text = invalid
            ? "Check lengths and wildcard values"
            : $"{feature.Key}    ·    {changed} tag {(changed == 1 ? "change" : "changes")}";
        summary.Foreground = invalid ? Warn : Muted;
    }

    internal async Task ExerciseSearch()
    {
        query.Text = "coffee";
        await Task.Delay(150);
        var cafe = list.Items.Cast<TagPreset>().First(p => p.Id == "amenity/cafe");
        list.SelectedItem = cafe;
        inputs["name"].Text = "Maple & Pine";
        inputs["cuisine"].Text = "coffee_shop";
        inputs["opening_hours"].Text = "Mo-Fr 07:00-18:00";
        await Task.Delay(170);
        using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(
            new((int)ClientSize.Width, (int)ClientSize.Height)
        );
        image.Render((Control)Content!);
        image.Save("presets.png");
        if (draft["name"] != "Maple & Pine" || draft["cuisine"] != "coffee_shop")
            throw new Exception("Form edit failed");
        groups.SelectedIndex = groupIds.IndexOf(BrandIndex.Group);
        query.Text = "mcdonalds";
        await Task.Delay(250);
        if (current?.Name != "McDonald's" || draft.ContainsKey("opening_hours"))
            throw new Exception("Brand filter or draft isolation failed");
        inputs["opening_hours"].Text = "Mo-Su 06:00-23:00";
        await Task.Delay(180);
        image.Render((Control)Content!);
        image.Save("brands.png");
        Accept();
    }

    void Accept()
    {
        if (apply.IsEnabled && current != null)
            Close(new Tags(draft));
    }
}
