using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

partial class Editor
{
    readonly Task<PresetCatalog> initialCatalog = Task.Run(PresetStore.Load);
    PresetCatalog? catalog;
    readonly StackPanel presetCard = Col(8);
    readonly TextBlock schemaVersion = T("Loading iD presets…", UiMetrics.SmallFont, Muted, true);
    readonly Button schemaButton;

    async void LoadCatalog()
    {
        try
        {
            UseCatalog(await initialCatalog);
        }
        catch (Exception e)
        {
            schemaVersion.Text = "Presets unavailable";
            Status(e.Message);
        }
    }

    void UseCatalog(PresetCatalog value)
    {
        catalog = value;
        schemaVersion.Text = $"iD presets   {value.Version}";
        ToolTip.SetTip(
            schemaVersion,
            $"{value.Presets.Count:N0} definitions · {value.Fields.Count:N0} fields · {value.Brands.All.Length:N0} brands"
        );
        schemaButton.IsEnabled = true;
        UpdatePresetCard();
    }

    void UpdatePresetCard()
    {
        presetCard.Children.Clear();
        if (Selected is not { } key || Doc.Find(key) is not { } f)
            return;
        if (catalog == null)
        {
            presetCard.Children.Add(T("Loading presets…", UiMetrics.SmallFont, Muted));
            return;
        }
        string geometry = PresetCatalog.Geometry(Doc, f);
        var matched = catalog.Match(geometry, f.Tags);
        var choose = Btn("", () => OpenPresets(), "tag", Keybinds.Preset);
        choose.HorizontalAlignment = HorizontalAlignment.Stretch;
        choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        choose.Padding = new(12, 10);
        var label = matched == null || matched.Id == "area" ? "Choose a preset" : matched.Name;
        choose.Content = Columns(
            "Auto,*,Auto",
            Icon("tag", Mint),
            new Border { Margin = new(10, 0), Child = T(label, UiMetrics.BodyFont, Palette.Text, true) },
            Icon("go", Muted, 16)
        );
        presetCard.Children.Add(
            Columns("*,Auto", Section("Feature preset"), T(geometry, UiMetrics.SmallFont, Muted))
        );
        presetCard.Children.Add(choose);
        if (matched?.BrandType is { } kind)
            presetCard.Children.Add(T("Brand   ·   " + kind, UiMetrics.SmallFont, Mint));
        if (f.Tags.Count == 0 || f.Tags.Count == 1 && f.Get("area") == "yes")
        {
            var shortcuts = new WrapPanel();
            var defaults = catalog
                .Defaults[geometry]
                .SelectMany(id =>
                    catalog.Categories.TryGetValue(id, out var category)
                        ? category.Members.Take(1)
                        : Enumerable.Repeat(id, 1)
                );
            foreach (
                var id in defaults
                    .Distinct()
                    .Where(id =>
                        catalog.Presets.TryGetValue(id, out var p)
                        && p.Searchable
                        && p.Geometry.Contains(geometry)
                        && p.Add.Count > 0
                        && id != "area"
                    )
                    .Take(3)
            )
            {
                var p = catalog.Presets[id];
                var button = Btn(p.Name, () => OpenPresets(id), tip: p.Summary);
                button.Margin = new(0, 0, 5, 4);
                button.MaxWidth = 275;
                shortcuts.Children.Add(button);
            }
            if (shortcuts.Children.Count != 0)
                presetCard.Children.Add(shortcuts);
        }
    }

    async void OpenPresets(string? initial = null)
    {
        if (
            busy
            || Cam.Overview
            || catalog == null
            || !ApplyTags()
            || Selected is not { } key
            || Doc.Find(key) is not { } f
        )
            return;
        string g = PresetCatalog.Geometry(Doc, f);
        var picker = new PresetPicker(catalog, f, g, catalog.Match(g, f.Tags), initial)
        {
            Height = Math.Clamp(ClientSize.Height - 54, 480, 690),
        };
        var result = await picker.ShowDialog<Tags?>(this);
        if (result != null)
        {
            if (Doc.Find(key) != f || PresetCatalog.Geometry(Doc, f) != g)
            {
                Status("Feature changed. Reopen presets to review.");
                UpdatePresetCard();
                return;
            }
            Commit([f with { Tags = result }], key);
            Status($"Preset applied · {Keybinds.Undo.Keys} to undo");
        }
        overlay.Focus();
    }

    async void ManagePresets()
    {
        if (catalog == null || TopLevel.GetTopLevel(schemaButton) is not Window owner)
            return;
        var window = new Window
        {
            Width = 470,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Title = "Preset updates",
            Background = Palette.Panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        using var life = new CancellationTokenSource();
        var token = life.Token;
        var body = Col(
            15,
            Row(10, Icon("tag", Mint, 21), T("Preset updates", UiMetrics.TitleFont, Palette.Text, true))
        );
        body.Margin = new(22);
        window.Content = body;
        void SectionFor(PresetStore.Source source, string title, string description)
        {
            var version = T(source.Installed(catalog).ToString(), UiMetrics.BodyFont, Mint, true);
            var info = Note("Checking npm…");
            var buttons = Row(8);
            body.Children.Add(Rule());
            body.Children.Add(
                Col(
                    7,
                    Columns("*,Auto", T(title, UiMetrics.SectionFont, Palette.Text, true), version),
                    T(description, UiMetrics.SmallFont, Muted),
                    info,
                    buttons
                )
            );
            async Task Replace(PresetStore.Release? release)
            {
                body.IsEnabled = false;
                info.Text =
                    release == null ? "Restoring bundled data…" : "Downloading and checking the release…";
                try
                {
                    PresetCatalog updated;
                    if (release == null)
                    {
                        File.Delete(source.LocalFile);
                        updated = await Task.Run(PresetStore.Load, token);
                    }
                    else
                        updated = await PresetStore.Install(release, source.LocalFile, token);
                    if (token.IsCancellationRequested)
                        return;
                    UseCatalog(updated);
                    window.Close();
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested)
                    {
                        body.IsEnabled = true;
                        info.Text = "Update failed. " + ex.Message;
                    }
                }
            }
            if (File.Exists(source.LocalFile))
                buttons.Children.Add(Btn("Use bundled", async () => await Replace(null)));
            window.Opened += async (_, _) =>
            {
                try
                {
                    var latest = await PresetStore.Check(source, "latest", token);
                    if (token.IsCancellationRequested)
                        return;
                    if (latest.Version <= source.Installed(catalog))
                    {
                        info.Text = "Up to date";
                        return;
                    }
                    info.Text = "An update is available for your account.";
                    buttons.Children.Add(
                        Btn("Install " + latest.Version, async () => await Replace(latest), accent: true)
                    );
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested)
                        info.Text = "Could not check for updates. " + ex.Message;
                }
            };
        }
        SectionFor(
            PresetStore.Schema,
            "iD tagging schema",
            $"{catalog.Presets.Count:N0} presets   ·   {catalog.Fields.Count:N0} fields   ·   English"
        );
        SectionFor(
            PresetStore.Brands,
            "Name Suggestion Index",
            $"{catalog.Brands.All.Length:N0} brand presets"
        );
        var close = Btn("Close", () => window.Close());
        close.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(close);
        window.Closed += (_, _) => life.Cancel();
        await window.ShowDialog(owner);
    }
}
