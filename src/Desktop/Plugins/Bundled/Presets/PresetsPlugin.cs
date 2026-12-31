using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

/// <summary>Loads tagging data and registers the preset picker and update controls.</summary>
public sealed class PresetsPlugin : IAtlasPlugin, IPresetSource
{
    /// <inheritdoc/>
    public Control? PickerAnchor { get; set; }

    internal PresetPicker? Picker { get; private set; }
    Key? drawn;
    readonly PresetsKeys bindings = new();

    Editor editor = null!;

    /// <inheritdoc/>
    public PresetCatalog? Catalog { get; private set; }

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
            // Parse while the shell is built. Publish only after the editor opens.
            initialCatalog = Task.Run(PresetStore.Load);
        });
        p.RegisterShortcut(bindings.Find);
        p.RegisterShortcut(bindings.Accept);
        p.RegisterShortcut(bindings.Previous);
        p.RegisterShortcut(bindings.Next);
        p.RegisterShortcut(bindings.Choose);
        p.RegisterShortcut(bindings.ClosePicker);
        p.Command(bindings.Preset, _ => OpenPresets());
        p.OnDocumentChanged(
            (_, change) =>
            {
                drawn = NewlyDrawn(change);
                // Finishing a tool can clear selection before selecting the new feature.
                if (drawn != null)
                    Dispatcher.UIThread.Post(OpenAfterDrawing, DispatcherPriority.Loaded);
            }
        );
        p.On(EditorEvent.DocumentReplaced, _ => drawn = null);
        p.On(EditorEvent.InspectorClearing, _ => Picker?.Hide());
        p.On(EditorEvent.Closed, _ =>
        {
            Picker?.Hide();
            initialCatalog = null;
            Catalog = null;
        });
        p.FeatureMenu(
            bindings.Preset.Id,
            "Edit preset",
            e => e.Selection.Count == 1 && Catalog != null,
            10,
            icon: "tag",
            section: "inspect"
        );
        p.Settings("presets", "Presets", _ => PresetSettings(), 20, "tag");
        p.On(EditorEvent.Opened, _ => Published = PublishCatalog());
    }

    static Key? NewlyDrawn(DocumentChange change)
    {
        if (change.Kind != ChangeKind.Commit || change.Origin != "editing")
            return null;
        if (change.Edits is [{ Before: null, After: { Key.Type: Kind.Node, Tags.Count: 0 } point }])
            return point.Key;
        // A way can reuse existing nodes. Only its new vertices are in the batch.
        foreach (var edit in change.Edits)
            if (
                edit is { Before: null, After: { Key.Type: Kind.Way } way }
                && (way.Tags.Count == 0 || way.Tags.Count == 1 && way.Get("area") == "yes")
            )
                return way.Key;
        return null;
    }

    void OpenAfterDrawing()
    {
        if (Catalog == null || drawn == null)
            return;
        var key = drawn;
        drawn = null;
        if (
            editor.Selection.Count == 1
            && editor.Selected == key
            && PickerAnchor is { IsEffectivelyVisible: true }
            && !editor.HasPendingEdits
        )
            OpenPresets();
    }

    /// <summary>Shows the installed tagging data version and the button to check for updates.</summary>
    Control PresetSettings()
    {
        return Col(
            14,
            Section("Tagging data"),
            Note(
                "Check for updates to the iD tagging schema and Name Suggestion Index. AtlasForge checks the npm registry only when requested."
            ),
            Columns("*,Auto", schemaVersion, schemaButton)
        );
    }

    /// <summary>First background load of the tagging data. Starts while the editor is initializing.</summary>
    Task<PresetCatalog>? initialCatalog;
    internal Task Published { get; private set; } = Task.CompletedTask;

    /// <summary>Shows the installed preset version or the current loading state.</summary>
    readonly TextBlock schemaVersion = T("Loading iD presets…", UiMetrics.SmallFont, Muted, true);

    /// <summary>Opens the update dialog once the catalog is available.</summary>
    Button schemaButton = null!;

    /// <summary>Publish the background load after opening and report failures in the editor.</summary>
    async Task PublishCatalog()
    {
        try
        {
            var value = await initialCatalog!;
            if (initialCatalog != null)
                UseCatalog(value);
        }
        catch (Exception e)
        {
            if (initialCatalog == null)
                return;
            schemaVersion.Text = "Presets unavailable";
            ToolTip.SetTip(schemaVersion, e.Message);
        }
        finally
        {
            initialCatalog = null;
        }
    }

    /// <summary>Makes the loaded presets available to the current tag form and update dialog.</summary>
    internal void UseCatalog(PresetCatalog value)
    {
        Catalog = value;
        schemaVersion.Text = $"iD presets   {value.Version}";
        ToolTip.SetTip(
            schemaVersion,
            $"{value.Presets.Count:N0} definitions · {value.Fields.Count:N0} fields · {value.Brands.All.Length:N0} brands"
        );
        schemaButton.IsEnabled = true;
        Changed?.Invoke(value);
        OpenAfterDrawing();
    }

    /// <summary>Opens the picker for the selected feature and checks for changes before applying the result.</summary>
    void OpenPresets()
    {
        drawn = null;
        if (
            editor.IsBusy
            || editor.Selection.Count != 1
            || editor.Camera.Overview
            || Catalog == null
            || !editor.ApplyPendingEdits()
            || editor.Selected is not { } key
            || editor.Doc.Find(key) is not { } f
        )
            return;
        Picker?.Hide();
        var doc = editor.Doc;
        string g = PresetCatalog.Geometry(doc, f);
        var recent = editor.Preferences.Get<string[]>(PresetHistory.Key, []);
        var picker = new PresetPicker(bindings, Catalog, f, g, Catalog.Match(g, f.Tags), recent)
        {
            Document = doc,
        };
        Picker = picker;
        picker.Closed += (_, _) =>
        {
            if (Picker == picker)
                Picker = null;
        };
        picker.Chosen += (id, tags) =>
        {
            if (
                editor.Doc != doc
                || editor.Selected != key
                || doc.Find(key) != f
                || PresetCatalog.Geometry(doc, f) != g
            )
                return;
            if (tags != null)
                editor.Commit([f with { Tags = tags }], key, origin: pluginId);
            editor.SetPreference(PresetHistory.Key, PresetHistory.Record(recent, id));
            editor.Surface.Focus();
        };
        picker.ShowAt(PickerAnchor ?? editor.Surface);
    }

    /// <summary>Checks for preset and brand updates and lets the user install or restore bundled data.</summary>
    async void ManagePresets()
    {
        if (Catalog is not { } catalog || TopLevel.GetTopLevel(schemaButton) is not Window owner)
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
