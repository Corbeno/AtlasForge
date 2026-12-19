using Avalonia.Platform.Storage;
using static AtlasForge.Ui;
using B = AtlasForge.Keybinds;

namespace AtlasForge;

/// <summary>Registers local file commands and opens a file supplied at startup.</summary>
internal sealed class FilesPlugin : IAtlasPlugin
{
    Editor editor = null!;

    public void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.Starting, e => editor = e);
        p.Command(B.Open, _ => Open());
        p.Command(B.Save, e => StartSave(false));
        p.Command(B.Export, e => StartSave(true));
        p.Add(
            "files",
            UiSlot.HeaderLeft,
            e =>
                Row(
                    4,
                    e.CommandButton("Open", "open", B.Open, flat: true),
                    e.CommandButton("Save", "save", B.Save, flat: true),
                    e.CommandButton("Export", "export", B.Export, flat: true)
                ),
            20
        );
        p.On(EditorEvent.Ready, e =>
        {
            if (Program.Args.FirstOrDefault() is string arg && File.Exists(arg))
            {
                e.Downloads.Reset(false);
                e.IsLocal = true;
            }
        });
        p.On(EditorEvent.Opened, e =>
        {
            if (Program.Args.FirstOrDefault() is string arg && File.Exists(arg))
            {
                Open(arg);
            }
        });
    }

    async void StartSave(bool diff) => await editor.RunBusy(() => Save(diff));

    /// <summary>Opens the startup file or asks the user to choose a local map.</summary>
    async void Open(string? path = null)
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
            await editor.RunBusy(() => Load(path));
        }
        catch (Exception e)
        {
            await editor.Alert("Open failed", e.Message);
        }
    }

    /// <summary>Reads a local map in the background and replaces the document only after a successful read.</summary>
    /// <param name="path">Local path to the OSM file.</param>
    async Task Load(string path)
    {
        editor.IsEnabled = false;
        try
        {
            var doc = await Task.Run(() =>
            {
                var d = new Document();
                d.Merge(Osm.Open(path));
                return d;
            });
            FrameDocument(editor.Camera, doc);
            editor.Replace(doc, Path.GetFileName(path), false);
        }
        finally
        {
            editor.IsEnabled = true;
        }
    }

    /// <summary>Place a newly opened file in the viewport before showing its geometry.</summary>
    internal static void FrameDocument(Camera camera, Document doc)
    {
        if (doc.Index.Shapes.Count == 0)
            return;
        var extent = Shape.Extent(
            doc.Items.Values.Where(f => f.Key.Type == Kind.Node).Select(f => f.Position)
        );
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
    async Task Save(bool diff)
    {
        if (!editor.ApplyPendingEdits())
            return;
        if (editor.Draft.Count > 0)
        {
            await editor.Alert("Drawing in progress", "Finish or cancel the drawing before saving.");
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
                    FileTypeChoices = [new(diff ? "OSM changes" : "OSM XML") { Patterns = ["*." + ext] }],
                }
            );
            if (file?.TryGetLocalPath() is not string path)
                return;
            var changes = diff ? [] : editor.Doc.UnsavedChanges.ToArray();
            var snapshot = editor.Doc.Snapshot(diff);
            await Task.Run(() => Osm.Save(path, snapshot, diff));
            if (!diff)
            {
                editor.MarkSaved(changes, Path.GetFileName(path));
            }
        }
        catch (Exception e)
        {
            await editor.Alert(diff ? "Export failed" : "Save failed", e.Message);
        }
    }
}
