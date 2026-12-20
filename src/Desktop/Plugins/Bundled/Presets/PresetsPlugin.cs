using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

/// <summary>Loads tagging data and registers the preset picker and update controls.</summary>
public sealed class PresetsPlugin : IAtlasPlugin, IPresetSource
{
    internal readonly PresetsKeys bindings = new();

    Editor editor = null!;

    /// <inheritdoc/>
    public PresetCatalog? Catalog => catalog;

    /// <inheritdoc/>
    public event Action<PresetCatalog>? Changed;

    string pluginId = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        pluginId = p.Id;
        p.Service<IPresetSource>(this);
        p.CliCommand("bundle-presets", (args, token) =>
            PresetStore.Refresh(PresetStore.Schema, args.FirstOrDefault() ?? "latest", token)
        );
        p.CliCommand("bundle-brands", (args, token) =>
            PresetStore.Refresh(PresetStore.Brands, args.FirstOrDefault() ?? "latest", token)
        );
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            schemaButton = Btn(
                "Check for updates",
                ManagePresets,
                tip: "Check iD presets and the Name Suggestion Index",
                flat: true
            );
            schemaButton.IsEnabled = false;
        });
        p.RegisterShortcut(bindings.Find);
        p.RegisterShortcut(bindings.Accept);
        p.RegisterShortcut(bindings.Previous);
        p.RegisterShortcut(bindings.Next);
        p.RegisterShortcut(bindings.Choose);
        p.RegisterShortcut(bindings.ClosePicker);
        p.CommandAsync(bindings.Preset, (_, token) => OpenPresets(token));
        p.FeatureMenu(bindings.Preset.Id, "Edit preset", e => e.Selection.Count == 1 && Catalog != null, 10);
        p.Settings("presets", "Presets", _ => PresetSettings(), 20, "tag");
        p.On(EditorEvent.Opened, _ => LoadCatalog());
    }

    /// <summary>Shows the installed tagging data version and the button to check for updates.</summary>
    Control PresetSettings()
    {
        var presets = Col(
            14,
            Section("Tagging data"),
            Note(
                "Check for updates to the iD tagging schema and Name Suggestion Index. AtlasForge checks the npm registry only when requested."
            ),
            Columns("*,Auto", schemaVersion, schemaButton)
        );

        return presets;
    }

    /// <summary>First background load of the tagging data. Starts when the presets plugin opens.</summary>
    internal Task<PresetCatalog> initialCatalog = null!;

    /// <summary>Current tagging data. Null until a catalog loads successfully.</summary>
    PresetCatalog? catalog;

    /// <summary>Shows the installed preset version or the current loading state.</summary>
    readonly TextBlock schemaVersion = T("Loading iD presets…", UiMetrics.SmallFont, Muted, true);

    /// <summary>Opens the update dialog once the catalog is available.</summary>
    Button schemaButton = null!;

    /// <summary>Loads preset data off the UI thread and reports failures in the editor.</summary>
    async void LoadCatalog()
    {
        try
        {
            initialCatalog = Task.Run(PresetStore.Load);
            UseCatalog(await initialCatalog);
        }
        catch (Exception e)
        {
            schemaVersion.Text = "Presets unavailable";
            ToolTip.SetTip(schemaVersion, e.Message);
        }
    }

    /// <summary>Makes the loaded presets available to the current tag form and update dialog.</summary>
    internal void UseCatalog(PresetCatalog value)
    {
        catalog = value;
        schemaVersion.Text = $"iD presets   {value.Version}";
        ToolTip.SetTip(
            schemaVersion,
            $"{value.Presets.Count:N0} definitions · {value.Fields.Count:N0} fields · {value.Brands.All.Length:N0} brands"
        );
        schemaButton.IsEnabled = true;
        Changed?.Invoke(value);
    }

    /// <summary>Opens the picker for the selected feature and checks for changes before applying the result.</summary>
    /// <param name="initial">Optional preferred preset ID for the picker.</param>
    /// <param name="token">Stop when the original document closes.</param>
    async Task OpenPresets(CancellationToken token, string? initial = null)
    {
        if (
            editor.IsBusy
            || editor.Camera.Overview
            || catalog == null
            || !editor.ApplyPendingEdits()
            || editor.Selected is not { } key
            || editor.Doc.Find(key) is not { } f
        )
            return;
        string g = PresetCatalog.Geometry(editor.Doc, f);
        var picker = new PresetPicker(bindings, catalog, f, g, catalog.Match(g, f.Tags), initial)
        {
            Document = editor.Doc,
            Height = Math.Clamp(editor.ClientSize.Height - 54, 480, 690),
        };
        var result = await picker.ShowDialog<Tags?>(editor);
        token.ThrowIfCancellationRequested();
        if (result != null)
        {
            if (editor.Doc.Find(key) != f || PresetCatalog.Geometry(editor.Doc, f) != g)
            {
                await editor.Alert("Feature changed", "Reopen presets to review the updated feature.");
                editor.RefreshInspector();
                return;
            }
            editor.Commit([f with { Tags = result }], key, origin: pluginId);
        }
        editor.Surface.Focus();
    }

    /// <summary>Checks for preset and brand updates and lets the user install or restore bundled data.</summary>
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
