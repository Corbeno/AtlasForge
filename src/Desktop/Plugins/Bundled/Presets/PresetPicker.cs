using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

sealed class PresetPicker : Flyout
{
    internal event Action<string, Tags?>? Chosen;
    readonly string[] recent;
    readonly Grid root = new()
    {
        Width = 368,
        Height = 440,
        Background = Palette.Panel,
    };
    readonly Grid menu;
    readonly Grid review;
    readonly PresetCatalog catalog;
    internal Document? Document { get; init; }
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
    bool unchanged;

    readonly PresetsKeys bindings;

    public PresetPicker(
        PresetsKeys bindings,
        PresetCatalog catalog,
        Feature feature,
        string geometry,
        TagPreset? previous,
        string[] recent
    )
    {
        this.bindings = bindings;
        this.catalog = catalog;
        this.feature = feature;
        this.geometry = geometry;
        this.previous = previous;
        this.recent = recent;
        Placement = PlacementMode.BottomEdgeAlignedRight;
        FlyoutPresenterClasses.Add("atlas-menu");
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
        filters.Margin = new(0, 0, 0, 8);
        list.Styles.Add(
            new Style(s => s.OfType<ListBoxItem>())
            {
                Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(0)) },
            }
        );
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
                var choose = Btn("", () => Choose(item), flat: true);
                choose.Padding = new(8, 4);
                choose.HorizontalAlignment = choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                choose.Content = stack;
                var edit = Btn("", () => Review(item), "go", "Review tags and fields", flat: true);
                return Columns("*,Auto", choose, edit);
            }
        );
        list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        menu = new Grid { RowDefinitions = new("Auto,*") };
        Grid.SetRow(list, 1);
        menu.Children.Add(filters);
        menu.Children.Add(list);
        form.Margin = new(4, 8);
        scroll = new ScrollViewer
        {
            Content = form,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        apply = Btn("Apply preset", Accept, "check", bindings.Accept, true);
        var bottom = Col(6, summary, Row(9, Btn("Back", Back), apply));
        review = new Grid { RowDefinitions = new("*,Auto"), IsVisible = false };
        Grid.SetRow(bottom, 1);
        review.Children.Add(scroll);
        review.Children.Add(bottom);
        root.Children.Add(menu);
        root.Children.Add(review);
        Content = root;
        query.TextChanged += (_, _) => Search();
        groups.SelectionChanged += (_, _) => Search();
        query.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if ((bindings.Previous.Matches(e) || bindings.Next.Matches(e)) && list.ItemCount > 0)
                {
                    list.SelectedIndex = Math.Clamp(
                        list.SelectedIndex + (bindings.Previous.Matches(e) ? -1 : 1),
                        0,
                        list.ItemCount - 1
                    );
                    list.ScrollIntoView(list.SelectedIndex);
                    e.Handled = true;
                }
            },
            RoutingStrategies.Tunnel
        );
        root.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if (bindings.ClosePicker.Matches(e))
                    Hide();
                else if (
                    menu.IsVisible
                    && (
                        (
                            bindings.Choose.Matches(e)
                            && (query.IsFocused || list.IsKeyboardFocusWithin && e.Source is not Button)
                        ) || bindings.Accept.Matches(e)
                    )
                    && list.SelectedItem is TagPreset selected
                )
                    Choose(selected);
                else if (review.IsVisible && apply.IsEnabled && bindings.Accept.Matches(e))
                    Accept();
                else if (bindings.Find.Matches(e))
                {
                    Back();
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
            Search();
            query.Focus();
        };
    }

    void Search()
    {
        var category = groupIds[Math.Max(groups.SelectedIndex, 0)];
        var results = catalog.Search(
            geometry,
            query.Text ?? "",
            category,
            feature.Get("addr:country"),
            previous
        );
        if (string.IsNullOrWhiteSpace(query.Text))
            results = PresetHistory.Order(results, recent, catalog, geometry, category, previous);
        count.Text =
            $"{results.Length:N0} matches"
            + (
                groups.SelectedIndex == 0
                && string.IsNullOrWhiteSpace(query.Text)
                && catalog.Brands.For(geometry).Length > 0
                    ? "   ·   Type to find brands"
                    : ""
            );
        list.ItemsSource = results;
        list.SelectedIndex = results.Length == 0 ? -1 : 0;
        if (results.Length > 0)
            list.ScrollIntoView(0);
    }

    void Back()
    {
        review.IsVisible = false;
        menu.IsVisible = true;
        query.Focus();
    }

    void Choose(TagPreset preset)
    {
        Review(preset);
        if (unchanged || apply.IsEnabled)
            Accept();
    }

    void Review(TagPreset preset)
    {
        menu.IsVisible = false;
        review.IsVisible = true;
        Display(preset);
        apply.Focus();
    }

    void Display(TagPreset preset)
    {
        current = preset;
        form.Children.Clear();
        diff = Col(5);
        inputs.Clear();
        scroll.Offset = default;
        if (!drafts.TryGetValue(preset.Id, out var saved))
        {
            saved = catalog.Change(feature, geometry, previous, preset, Document);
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
        FieldControls.Choose(
            bindings.Choose,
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
        var value = FieldControls.WithOptions(bindings.Choose, row, input);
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
                pair.Key.Length > Osm.MaxTagLength
                || pair.Value.Length > Osm.MaxTagLength
                || pair.Value == "*"
            )
        );
        unchanged = changed == 0;
        apply.IsEnabled = changed != 0 && !invalid;
        summary.Text = invalid
            ? "Check lengths and wildcard values"
            : $"{feature.Key}    ·    {changed} tag {(changed == 1 ? "change" : "changes")}";
        summary.Foreground = invalid ? Warn : Muted;
    }

    internal void ExerciseRecent()
    {
        using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(
            new((int)root.Bounds.Width, (int)root.Bounds.Height)
        );
        image.Render(root);
        image.Save("preset-dropdown.png");
        if (list.SelectedItem is not TagPreset { Name: "McDonald's" } first)
            throw new Exception("Recent preset missing");
        Choose(first);
    }

    internal async Task ExerciseSearch()
    {
        query.Text = "coffee";
        await Task.Delay(150);
        var cafe = list.Items.Cast<TagPreset>().First(p => p.Id == "amenity/cafe");
        Review(cafe);
        inputs["name"].Text = "Maple & Pine";
        inputs["cuisine"].Text = "coffee_shop";
        inputs["opening_hours"].Text = "Mo-Fr 07:00-18:00";
        await Task.Delay(170);
        using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(
            new((int)root.Bounds.Width, (int)root.Bounds.Height)
        );
        image.Render((Control)Content!);
        image.Save("presets.png");
        if (draft["name"] != "Maple & Pine" || draft["cuisine"] != "coffee_shop")
            throw new Exception("Form edit failed");
        Back();
        groups.SelectedIndex = groupIds.IndexOf(BrandIndex.Group);
        query.Text = "mcdonalds";
        await Task.Delay(250);
        Review((TagPreset)list.SelectedItem!);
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
        if (current == null || (!unchanged && !apply.IsEnabled))
            return;
        Hide();
        Chosen?.Invoke(current.Id, unchanged ? null : new Tags(draft));
    }
}
