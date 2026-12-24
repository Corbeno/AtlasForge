using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

sealed class TagForm : StackPanel
{
    readonly Document document;
    Feature feature;
    readonly Action<TagForm> apply;
    readonly Button details;
    IDisposable? pendingEdit;
    readonly Button choose;
    readonly TextBlock type = T("", UiMetrics.BodyFont, Palette.Text, true);
    readonly TextBlock count = Section("Tags");
    readonly TextBlock warning = Note("");
    readonly StackPanel fields = Col(6);
    readonly HashSet<string> extras = new();
    readonly IFieldSource? catalog;
    (string Id, string Name)? preset;
    string geometry = "";
    bool syncing;

    internal readonly Dictionary<string, TextBox> Inputs = new();
    internal readonly TextBox Raw = Field("key=value");
    public Tags Draft { get; private set; }
    public string? Error { get; private set; }
    public bool Dirty =>
        Error != null || Draft.Count != feature.Tags.Count || Draft.Any(p => feature.Get(p.Key) != p.Value);

    readonly Shortcut tagEnter;

    public TagForm(
        Shortcut tagEnter,
        Shortcut? presetKey,
        Document document,
        Feature feature,
        IFieldSource? catalog,
        Action? openPreset,
        Action<TagForm> apply,
        string info
    )
    {
        this.tagEnter = tagEnter;
        this.document = document;
        this.feature = feature;
        this.apply = apply;
        Draft = new(feature.Tags);
        Spacing = 7;

        Children.Add(Section("Feature type"));
        choose =
            presetKey == null
                ? Btn("", openPreset ?? (() => { }), "tag", "Choose a preset")
                : Btn("", openPreset ?? (() => { }), "tag", presetKey);
        choose.IsVisible = openPreset != null;
        choose.HorizontalAlignment = choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        choose.Padding = new(12, 11);
        type.Margin = new(10, 0);
        type.TextWrapping = TextWrapping.Wrap;
        choose.Content = Columns(
            "Auto,*,Auto",
            Icon(
                feature.Key.Type == Kind.Node ? "point"
                    : document.IsArea(feature) ? "area"
                    : "way",
                Mint,
                20
            ),
            type,
            Icon("chevron", Muted, 16)
        );
        if (choose.IsVisible)
            catalog?.BindPicker(choose);
        details = Btn("", null, "info", info, flat: true);
        ToolTip.SetShowDelay(details, 150);
        ToolTip.SetPlacement(details, PlacementMode.Left);
        details.Click += (_, _) => ToolTip.SetIsOpen(details, true);
        Children.Add(Columns("*,Auto", openPreset == null ? T(document.Title(feature)) : choose, details));

        var arrow = Icon("chevron", Mint, 16);
        var toggle = Btn(
            "",
            () =>
            {
                fields.IsVisible = !fields.IsVisible;
                arrow.RenderTransform = new RotateTransform(fields.IsVisible ? 0 : -90);
            },
            tip: "Show or hide fields",
            flat: true
        );
        toggle.Content = Row(6, arrow, Section("Fields"));
        toggle.Padding = new(0);
        toggle.MinHeight = 26;
        Children.Add(toggle);
        Children.Add(fields);

        Raw.AcceptsReturn = true;
        Raw.VerticalContentAlignment = VerticalAlignment.Top;
        Raw.TextWrapping = TextWrapping.Wrap;
        Raw.FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace");
        Raw.FontSize = UiMetrics.InspectorInputFont;
        Raw.MinHeight = 160;
        Raw.MaxHeight = 285;
        ScrollViewer.SetVerticalScrollBarVisibility(Raw, ScrollBarVisibility.Auto);
        Raw.Text = TagText.Format(Draft);
        Raw.TextChanging += (_, _) => ReadRaw();
        var copy = Btn(
            "",
            () =>
            {
                Raw.Focus();
                Raw.SelectAll();
                Raw.Copy();
            },
            "copy",
            "Copy all tags",
            flat: true
        );
        Children.Add(Columns("*,Auto", count, copy));
        Children.Add(Raw);
        warning.Foreground = Warn;
        warning.IsVisible = false;
        Children.Add(warning);
        LostFocus += (_, e) =>
        {
            if (e.Source is TextBox && Error == null && Dirty)
                apply(this);
        };
        DetachedFromVisualTree += (_, _) => pendingEdit?.Dispose();
        this.catalog = catalog;
        RefreshFields();
    }

    void ScheduleEdit()
    {
        pendingEdit?.Dispose();
        if (Error == null && Dirty)
            pendingEdit = DispatcherTimer.RunOnce(
                () => apply(this),
                TimeSpan.FromMilliseconds(UiMetrics.TagEditDelayMs)
            );
    }

    public void AcceptChanges(Feature saved, string info)
    {
        pendingEdit?.Dispose();
        feature = saved;
        ToolTip.SetTip(details, info);
    }

    public void RefreshFields()
    {
        choose.IsEnabled = catalog?.Ready == true;
        UpdateType();
        BuildFields();
    }

    void UpdateType()
    {
        geometry = document.Geometry(feature with { Tags = Draft });
        preset = catalog?.Match(geometry, Draft);
        type.Text =
            !choose.IsVisible ? geometry
            : catalog?.Ready != true ? "Loading presets…"
            : preset == null || preset.Value.Id == "area" ? "Choose a preset"
            : preset.Value.Name;
        count.Text = $"TAGS  ({Draft.Count})";
    }

    void ReadRaw()
    {
        if (syncing)
            return;
        Error = TagText.Parse(Raw.Text ?? "", out var next);
        warning.Text = Error;
        warning.IsVisible = Error != null;
        fields.IsEnabled = Error == null;
        if (Error != null)
        {
            pendingEdit?.Dispose();
            return;
        }
        var previous = preset;
        var oldGeometry = geometry;
        bool newKeys = next.Keys.Any(key => !Draft.ContainsKey(key));
        Draft = next;
        UpdateType();
        ScheduleEdit();
        if (previous != preset || geometry != oldGeometry || newKeys)
            BuildFields();
        else
        {
            syncing = true;
            foreach (var (key, input) in Inputs)
                input.Text = Draft.GetValueOrDefault(key, "");
            syncing = false;
        }
    }

    TextBox Input(string key, string placeholder)
    {
        var input = Field(placeholder, Draft.GetValueOrDefault(key, ""));
        Inputs.Add(key, input);
        input.FontSize = UiMetrics.InspectorInputFont;
        input.Padding = new(9, 8);
        input.MinHeight = 40;
        ToolTip.SetTip(input, key);
        input.TextChanging += (_, _) =>
        {
            if (syncing)
                return;
            var value = input.Text?.Trim() ?? "";
            if (value.Length == 0)
                Draft.Remove(key);
            else
                Draft[key] = value;
            syncing = true;
            Raw.Text = TagText.Format(Draft);
            syncing = false;
            Error = Draft.Values.Any(v => v.Length > Osm.MaxTagLength)
                ? $"Tag values may contain at most {Osm.MaxTagLength} characters."
                : null;
            warning.Text = Error;
            warning.IsVisible = Error != null;
            UpdateType();
            ScheduleEdit();
        };
        input.AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (tagEnter.Matches(e))
                {
                    e.Handled = true;
                    apply(this);
                }
            },
            RoutingStrategies.Tunnel
        );
        return input;
    }

    void BuildFields()
    {
        fields.Children.Clear();
        Inputs.Clear();
        var available = catalog?.Fields(geometry, Draft) ?? new();
        void Add(string key, string label, string placeholder, SuggestedField? row = null)
        {
            var input = Input(key, placeholder);
            var caption = T(label, UiMetrics.BodyFont, Muted, true);
            ToolTip.SetTip(caption, key);
            fields.Children.Add(Col(3, caption, row == null ? input : row.Build(input)));
        }
        Add("name", "Name", "Common name (if any)");
        void AddRow(SuggestedField row) =>
            Add(row.Key, row.Label, row.Hint != "" ? row.Hint : "Unknown", row);
        if (Draft.ContainsKey("building") && available.TryGetValue("building", out var building))
            AddRow(building);

        if (
            geometry is "area" or "point"
            || Draft.Keys.Any(k => k.StartsWith("addr:", StringComparison.Ordinal))
        )
        {
            var top = Columns(
                "1*,3*,1*",
                Input("addr:housenumber", "No."),
                Input("addr:street", "Street"),
                Input("addr:unit", "Unit")
            );
            var bottom = Columns(
                "2*,1*,1.2*",
                Input("addr:city", "City"),
                Input("addr:state", "State"),
                Input("addr:postcode", "Postcode")
            );
            top.ColumnSpacing = bottom.ColumnSpacing = 4;
            fields.Children.Add(Col(4, T("Address", UiMetrics.BodyFont, Muted, true), top, bottom));
        }
        int suggested = 0;
        foreach (var row in available.Values)
        {
            if (Inputs.ContainsKey(row.Key))
                continue;
            if (Draft.ContainsKey(row.Key) || extras.Contains(row.Key))
                AddRow(row);
            else if (suggested < 4 && row.Suggested)
            {
                suggested++;
                AddRow(row);
            }
        }

        var more = available.Values.Where(r => !Inputs.ContainsKey(r.Key)).OrderBy(r => r.Label).ToArray();
        if (more.Length == 0)
            return;
        Button add = null!;
        add = Btn("Add field", () => catalog!.Choose(add, more, row =>
                {
                    extras.Add(row.Key);
                    BuildFields();
                    var input = Inputs[row.Key];
                    Dispatcher.UIThread.Post(
                        () =>
                        {
                            input.Focus();
                            input.BringIntoView();
                        },
                        DispatcherPriority.Loaded
                    );
                }), "plus", flat: true);
        add.MinHeight = 28;
        add.Padding = new(5, 3);
        fields.Children.Add(add);
    }
}
