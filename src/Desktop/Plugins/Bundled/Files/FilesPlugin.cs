using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Registers local file commands and opens a file supplied at startup.</summary>
public sealed class FilesPlugin : IAtlasPlugin
{
    readonly FilesKeys bindings = new();

    Editor editor = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        var save = p.Icon("files.save", GetType().Assembly, "AtlasForge.Icons.save.svg");
        var export = p.Icon("files.export", GetType().Assembly, "AtlasForge.Icons.export.svg");
        p.On(EditorEvent.Starting, e => editor = e);
        var area = new DownloadArea();
        p.Tool(bindings.Download.Id, area, options: new(AllowOverview: true));
        p.Overlay("files.rectangle", 600, area.Draw);
        p.Add("files.download.hint", UiSlot.Map, _ => area.Hint);
        p.Command(bindings.Download, e => e.ActivateTool(bindings.Download.Id));
        p.CommandAsync(bindings.Clear, (e, token) => e.RunBusy(() => Clear(token)));
        p.CommandAsync(bindings.Open, (_, token) => Open(token));
        p.CommandAsync(bindings.Save, (e, token) => e.RunBusy(() => Save(false, token)));
        p.CommandAsync(bindings.Export, (e, token) => e.RunBusy(() => Save(true, token)));
        p.Add("files", UiSlot.HeaderLeft, e => FileMenu(e, save, export), 20);
        p.On(EditorEvent.Ready, e =>
        {
            if (PluginHost.Args.FirstOrDefault() is string arg && File.Exists(arg))
            {
                e.DataSource?.Reset();
                e.IsLocal = true;
            }
        });
        p.On(EditorEvent.Opened, e =>
        {
            if (PluginHost.Args.FirstOrDefault() is string arg && File.Exists(arg))
            {
                _ = Open(e.DocumentLifetime, arg);
            }
        });
    }

    Button FileMenu(Editor host, UiIcon save, UiIcon export)
    {
        var button = Btn("File", null, flat: true);
        ((StackPanel)button.Content!).Children.Add(Icon("chevron", Theme.Muted, 14));
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        Add("Open", "open", bindings.Open);
        Add("Save", save, bindings.Save);
        Add("Export", export, bindings.Export);
        menu.Items.Add(new Separator());
        Add("Download area", "globe", bindings.Download);
        Add("Clear map data", "close", bindings.Clear);
        button.Flyout = menu;
        return button;

        void Add(string label, UiIcon icon, Shortcut shortcut)
        {
            var keys = T(shortcut.Keys, UiMetrics.SmallFont, Theme.Mint, true);
            var header = Columns("*,Auto", T(label), keys);
            header.MinWidth = 180;
            header.ColumnSpacing = 20;
            var item = new MenuItem { Header = header, Icon = Icon(icon) };
            menu.Opening += (_, _) => keys.Text = shortcut.Keys;
            item.Click += (_, _) => host.Run(shortcut.Id);
            menu.Items.Add(item);
        }
    }

    async Task Clear(CancellationToken token)
    {
        if (!await editor.MayDiscard() || token.IsCancellationRequested)
            return;
        var connected = !editor.IsLocal;
        editor.Replace(new Document(), "Empty map", false);
        // Keep overview tiles available without restarting automatic downloads.
        if (connected)
        {
            editor.IsLocal = false;
            editor.View();
        }
    }

    /// <summary>Opens the startup file or asks the user to choose a local map.</summary>
    async Task Open(CancellationToken token, string? path = null)
    {
        if (editor.IsBusy)
            return;
        try
        {
            if (path == null)
            {
                var files = await editor.StorageProvider.OpenFilePickerAsync(
                    new()
                    {
                        Title = "Open OSM XML",
                        AllowMultiple = false,
                        FileTypeFilter =
                        [
                            new("OpenStreetMap XML") { Patterns = ["*.osm", "*.osm.gz", "*.xml"] },
                            FilePickerFileTypes.All,
                        ],
                    }
                );
                path = files.FirstOrDefault()?.TryGetLocalPath();
                if (path == null || !await editor.MayDiscard())
                    return;
            }
            if (!token.IsCancellationRequested)
                await editor.RunBusy(() => Load(path, token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested)
                await editor.Alert("Open failed", e.Message);
        }
    }

    /// <summary>Reads a local map in the background and replaces the document only after a successful read.</summary>
    /// <param name="path">Local path to the OSM file.</param>
    /// <param name="token">Stop if the current document is replaced.</param>
    async Task Load(string path, CancellationToken token)
    {
        editor.IsEnabled = false;
        try
        {
            Rect? extent = null;
            var doc = await editor.LoadDocumentAsync(
                (loaded, cancellation) =>
                {
                    var features = Osm.Open(path);
                    cancellation.ThrowIfCancellationRequested();
                    loaded.Merge(features);
                    extent = DocumentExtent(loaded);
                },
                token
            );
            if (token.IsCancellationRequested)
                return;
            if (extent is { } bounds)
                FrameDocument(editor.Camera, bounds);
            editor.Replace(doc, Path.GetFileName(path), false);
        }
        finally
        {
            editor.IsEnabled = true;
        }
    }

    internal static Rect? DocumentExtent(Document doc) =>
        doc.Index.Shapes.Count == 0
            ? null
            : Shape.Extent(doc.Items.Values.Where(f => f.Key.Type == Kind.Node).Select(f => f.Position));

    /// <summary>Place a newly opened file in the viewport before showing its geometry.</summary>
    internal static void FrameDocument(Camera camera, Rect extent)
    {
        var scale = Math.Min(
            camera.Size.Width / Math.Max(0.01, extent.Width),
            camera.Size.Height / Math.Max(0.01, extent.Height)
        );
        camera.Center = extent.Center;
        camera.Zoom = Math.Clamp(
            MapDefaults.ReferenceZoom + Math.Log2(MapDefaults.FitPaddingFactor * scale),
            camera.WorldZoom,
            MapDefaults.MaxFitZoom
        );
    }

    /// <summary>Applies pending tags and writes a snapshot of the document.</summary>
    /// <param name="diff">True exports only changes. False saves the full map and marks the snapshot as saved.</param>
    /// <param name="token">Stop if the current document is replaced.</param>
    async Task Save(bool diff, CancellationToken token)
    {
        if (!editor.ApplyPendingEdits())
            return;
        if (editor.PendingOperation != null)
        {
            await editor.Alert("Operation in progress", "Finish or cancel the operation before saving.");
            return;
        }
        if (diff && editor.Doc.Changes == 0)
        {
            await editor.Alert("Export changes", "There are no edits to export.");
            return;
        }
        try
        {
            string ext = diff ? "osc" : "osm";
            var file = await editor.StorageProvider.SaveFilePickerAsync(
                new()
                {
                    Title = diff ? "Export OSM changes" : "Save local OSM file",
                    SuggestedFileName = diff ? "changes.osc" : "map.osm",
                    DefaultExtension = ext,
                    ShowOverwritePrompt = true,
                    FileTypeChoices =
                    [
                        new(diff ? "OSM changes" : "OSM XML") { Patterns = ["*." + ext, "*." + ext + ".gz"] },
                    ],
                }
            );
            if (token.IsCancellationRequested || file?.TryGetLocalPath() is not string path)
                return;
            var document = editor.Doc;
            var changes = diff ? [] : document.UnsavedChanges.ToArray();
            var snapshot = document.Snapshot(diff);
            await Task.Run(() => Osm.Save(path, snapshot, diff));
            if (!diff && editor.Doc == document)
                editor.MarkSaved(changes, Path.GetFileName(path));
        }
        catch (Exception e)
        {
            await editor.Alert(diff ? "Export failed" : "Save failed", e.Message);
        }
    }
}
