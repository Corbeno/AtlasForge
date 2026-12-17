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
                LoadStartup(arg);
            }
        });
    }

    async void StartSave(bool diff) => await editor.RunBusy(() => Save(diff));

    async void LoadStartup(string path) => await editor.RunBusy(() => Load(path));

    /// <summary>Lets the user choose an OSM file, then checks for unsaved work before loading it.</summary>
    async void Open()
    {
        if (editor.IsBusy)
            return;
        try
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
            if (files.FirstOrDefault()?.TryGetLocalPath() is string path && await editor.MayDiscard())
                await editor.RunBusy(() => Load(path));
        }
        catch (Exception e)
        {
            editor.Status("Open failed · " + e.Message);
        }
    }

    /// <summary>Reads a local map in the background and replaces the document only after a successful read.</summary>
    /// <param name="path">Local path to the OSM file.</param>
    async Task Load(string path)
    {
        editor.Status("Reading OSM XML…");
        editor.IsEnabled = false;
        try
        {
            var doc = await Task.Run(() =>
            {
                var d = new Document();
                d.Merge(Osm.Open(path));
                return d;
            });
            editor.Replace(doc, Path.GetFileName(path), false);
            editor.Run(B.Fit.Id);
            editor.Status("Opened file · downloads paused");
        }
        catch (Exception e)
        {
            editor.Status("Open failed · " + e.Message);
        }
        finally
        {
            editor.IsEnabled = true;
        }
    }

    /// <summary>Applies pending tags and writes a snapshot of the document.</summary>
    /// <param name="diff">True exports only changes. False saves the full map and marks the snapshot as saved.</param>
    async Task Save(bool diff)
    {
        if (!editor.ApplyPendingEdits())
            return;
        if (editor.Draft.Count > 0)
        {
            editor.Status("Finish or cancel the drawing before saving");
            return;
        }
        if (diff && editor.Doc.Changes == 0)
        {
            editor.Status("No edits to export");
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
            var state = editor.Doc.State;
            var snapshot = editor.Doc.Snapshot(diff);
            await Task.Run(() => Osm.Save(path, snapshot, diff));
            if (!diff)
            {
                editor.MarkSaved(state, Path.GetFileName(path));
            }
            editor.Status((diff ? "Exported " : "Saved ") + Path.GetFileName(path));
        }
        catch (Exception e)
        {
            editor.Status("Save failed · " + e.Message);
        }
    }
}
