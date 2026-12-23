using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

public sealed partial class BuildingsPlugin
{
    readonly Flyout pickerMenu = new()
    {
        Placement = PlacementMode.BottomEdgeAlignedRight,
        FlyoutPresenterClasses = { "atlas-menu" },
    };
    TextBlock current = null!;

    static string Label(string value) =>
        value == "yes" ? "Generic" : char.ToUpperInvariant(value[0]) + value[1..].Replace('_', ' ');

    void RefreshLabel()
    {
        current.Text = Label(tags["building"]);
        if (tags.Count > 1)
            current.Text += "  +" + (tags.Count - 1);
    }

    Dictionary<string, string> saved = [];

    Control Picker()
    {
        current = T("");
        saved = editor.Preferences.Get("buildings.configurations", new Dictionary<string, string>());
        if (Parse(editor.Preferences.Get("buildings.tags", "building=yes"), out var loaded) == null)
            tags = loaded;
        RefreshLabel();
        current.MaxWidth = 155;
        current.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        var picker = Btn("", null, tip: "Building type and tags");
        picker.Content = Row(7, current, Icon("chevron", Palette.Muted, 14));
        picker.Flyout = pickerMenu;
        pickerMenu.Opening += OpenPicker;
        return picker;
    }

    static string? Parse(string text, out Tags result)
    {
        var error = TagText.Parse(text, out result);
        if (error != null)
            return error;
        return
            result.GetValueOrDefault("building") is null or "no" or "*"
            || result.GetValueOrDefault("area") == "no"
            ? "Choose a building type for an area."
            : null;
    }

    void Apply(Tags values)
    {
        tags = values;
        editor.SetPreference("buildings.tags", TagText.Format(tags));
        RefreshLabel();
        pickerMenu.Hide();
        editor.Surface.InvalidateVisual();
    }

    static Button Choice(string title, Action action, bool selected, string tip)
    {
        var button = Btn("", action, tip: tip, flat: true);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var ink = selected ? Palette.Mint : Palette.Text;
        if (selected)
            button.Background = Palette.ActiveTool;
        button.Content = Columns(
            "*,Auto",
            T(title, color: ink, bold: true),
            selected ? Icon("check", ink, 15) : new Border()
        );
        return button;
    }

    void OpenPicker(object? sender, EventArgs args)
    {
        var panel = Col(6);
        panel.Width = 280;
        pickerMenu.Content = new ScrollViewer
        {
            Content = panel,
            MaxHeight = 480,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        void Page(string title)
        {
            panel.Children.Clear();
            var back = Btn("", Home, "chevron", "Back to building types", flat: true);
            back.Content = new Avalonia.Controls.LayoutTransformControl
            {
                LayoutTransform = new Avalonia.Media.RotateTransform(90),
                Child = Icon("chevron"),
            };
            panel.Children.Add(Row(6, back, T(title, 14, bold: true)));
        }

        void AllTypes()
        {
            Page("Building type");
            var types = new Dictionary<string, Tags>();
            foreach (
                var type in new[]
                {
                    "yes",
                    "house",
                    "detached",
                    "garage",
                    "shed",
                    "apartments",
                    "commercial",
                    "industrial",
                    "residential",
                    "warehouse",
                    "barn",
                    "retail",
                    "school",
                    "church",
                    "roof",
                }
            )
                types[Label(type)] = new() { { "building", type } };
            if (editor.HasDependency("buildings", "presets"))
                AddPresets(types);
            var search = Field("Find a building type");
            var list = Col(2);
            void Filter()
            {
                list.Children.Clear();
                foreach (var (title, values) in types.OrderBy(pair => pair.Key))
                {
                    var text = TagText.Format(values);
                    if (
                        !(title + " " + text).Contains(
                            search.Text?.Trim() ?? "",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                        continue;
                    list.Children.Add(Choice(title, () => Apply(values), text == TagText.Format(tags), text));
                }
                if (list.Children.Count == 0)
                    list.Children.Add(Note("No matching types"));
            }
            search.TextChanged += (_, _) => Filter();
            panel.Children.Add(search);
            panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 280 });
            Filter();
            search.Focus();
        }

        void Edit()
        {
            Page("Default tags");
            var draft = Field("key=value", TagText.Format(tags));
            draft.AcceptsReturn = true;
            draft.Height = 110;
            draft.VerticalContentAlignment = VerticalAlignment.Top;
            var name = Field("Save as a preset (optional)");
            var error = Note("");
            error.Foreground = Palette.Warn;
            error.IsVisible = false;
            void Accept()
            {
                var message = Parse(draft.Text ?? "", out var values);
                if (message != null)
                {
                    error.Text = message;
                    error.IsVisible = true;
                    return;
                }
                var key = name.Text?.Trim() ?? "";
                if (key.Length > 0)
                {
                    saved[key] = TagText.Format(values);
                    editor.SetPreference("buildings.configurations", saved);
                }
                Apply(values);
            }
            var apply = Btn("Apply", Accept, accent: true);
            name.TextChanged += (_, _) =>
                apply.Content = T(
                    string.IsNullOrWhiteSpace(name.Text) ? "Apply"
                        : saved.ContainsKey(name.Text.Trim()) ? "Update preset and apply"
                        : "Save preset and apply",
                    color: Palette.Deep,
                    bold: true
                );
            apply.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(Col(8, Note("One key=value per line"), draft, name, error, apply));
        }

        void Home()
        {
            panel.Children.Clear();
            Button TypeButton(string type) =>
                Choice(
                    Label(type),
                    () => Apply(new() { { "building", type } }),
                    tags.Count == 1 && tags["building"] == type,
                    "building=" + type
                );
            var common = Col(
                2,
                Columns("*,*", TypeButton("yes"), TypeButton("house")),
                Columns("*,*", TypeButton("garage"), TypeButton("shed")),
                Columns("*,*", TypeButton("apartments"), TypeButton("commercial"))
            );
            var more = Btn("All types", AllTypes, flat: true);
            more.Content = T("All types", color: Palette.Mint, bold: true);
            var heading = Section("Building type");
            heading.Margin = new(8, 0);
            panel.Children.Add(Columns("*,Auto", heading, more));
            panel.Children.Add(common);
            if (saved.Count > 0)
            {
                var savedTitle = Section("Saved");
                savedTitle.Margin = new(8, 3, 0, 0);
                panel.Children.Add(savedTitle);
                var list = Col(2);
                foreach (var (key, data) in saved.OrderBy(pair => pair.Key))
                {
                    if (Parse(data, out var values) != null)
                        continue;
                    var remove = Btn(
                        "",
                        () =>
                        {
                            saved.Remove(key);
                            editor.SetPreference("buildings.configurations", saved);
                            Home();
                        },
                        "close",
                        "Remove " + key,
                        flat: true
                    );
                    list.Children.Add(
                        Columns(
                            "*,Auto",
                            Choice(key, () => Apply(values), data == TagText.Format(tags), data),
                            remove
                        )
                    );
                }
                panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 112 });
            }
            panel.Children.Add(Rule());
            var edit = Btn("Edit tags", Edit, "tag", TagText.Format(tags), flat: true);
            var summary = T(
                "building=" + tags["building"] + (tags.Count > 1 ? " +" + (tags.Count - 1) : ""),
                12,
                Palette.Muted
            );
            summary.HorizontalAlignment = HorizontalAlignment.Right;
            summary.Margin = new(0, 0, 8, 0);
            panel.Children.Add(Columns("Auto,*", edit, summary));
        }
        Home();
    }

    // Keep optional assembly references out of the picker when Presets is disabled.
    void AddPresets(Dictionary<string, Tags> types)
    {
        if (editor.GetService<IPresetSource>()?.Catalog is not { } catalog)
            return;
        foreach (
            var preset in catalog.Presets.Values.Where(p =>
                p.Searchable
                && p.Id.StartsWith("building/", StringComparison.Ordinal)
                && p.Geometry.Contains("area")
            )
        )
        {
            // Use a closed way so the catalog recognizes area tags just as it would after drawing.
            var values = catalog.Change(
                new Feature(new(Kind.Way, -1), 0, default, [1, 2, 3, 1]),
                "area",
                null,
                preset
            );
            if (values.TryGetValue("building", out var type) && type is not ("" or "no" or "*"))
                types[values.Count == 1 ? Label(type) : preset.Name + "  +" + (values.Count - 1)] = values;
        }
    }
}
