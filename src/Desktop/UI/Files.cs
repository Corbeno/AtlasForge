using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    async Task<bool> Ask(string title, string message, string ok = "Discard", bool cancel = true)
    {
        var window = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Background = Palette.Panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var buttons = Row(8);
        if (cancel)
            buttons.Children.Add(Btn("Cancel", () => window.Close(false)));
        buttons.Children.Add(Btn(ok, () => window.Close(true), accent: true));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var content = Col(16, T(title, UiMetrics.TitleFont, Palette.Text, true), Note(message), buttons);
        content.Margin = new(24);
        window.Content = content;
        return await window.ShowDialog<bool>(this);
    }

    async Task<bool> MayDiscard() =>
        !Unsaved
        || await Ask(
            "Discard unsaved edits?",
            "Save your work first to keep it. Unsaved changes and unfinished drawings will be lost."
        );

    async void ConfirmClose()
    {
        if (!await MayDiscard())
            return;
        closing = true;
        loader.Reset(false);
        Close();
    }

    async void NewLive()
    {
        if (busy || !await MayDiscard())
            return;
        Replace(new(), "Live map", true);
        Cam.Zoom = Math.Max(MapDefaults.DetailZoom, Cam.Zoom);
        View();
    }

    void Replace(Document doc, string name, bool download)
    {
        backgrounds.Select(BackgroundMap.MapOnly);
        offset = default;
        local = !download;
        loader.Reset(download);
        Map.Clear();
        Doc = doc;
        documentName = name;
        tagDirty = false;
        SetMode(Tool.Select);
        Map.Rebuild(Doc.Index);
        View();
    }

    async void Open()
    {
        if (busy)
            return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(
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
            if (files.FirstOrDefault()?.TryGetLocalPath() is string path && await MayDiscard())
                Load(path);
        }
        catch (Exception e)
        {
            Status("Open failed · " + e.Message);
        }
    }

    async void Load(string path)
    {
        busy = true;
        Status("Reading OSM XML…");
        IsEnabled = false;
        try
        {
            var doc = await Task.Run(() =>
            {
                var d = new Document();
                d.Merge(Osm.Open(path));
                return d;
            });
            Replace(doc, Path.GetFileName(path), false);
            Fit();
            Status("Opened file · downloads paused");
        }
        catch (Exception e)
        {
            Status("Open failed · " + e.Message);
        }
        finally
        {
            busy = false;
            IsEnabled = true;
        }
    }

    async void Save(bool diff)
    {
        if (busy || !ApplyTags())
            return;
        if (Draft.Count > 0)
        {
            Status("Finish or cancel the drawing before saving");
            return;
        }
        if (diff && Doc.Changes == 0)
        {
            Status("No edits to export");
            return;
        }
        busy = true;
        try
        {
            string ext = diff ? "osc" : "osm";
            var file = await StorageProvider.SaveFilePickerAsync(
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
            var state = Doc.State;
            var snapshot = Doc.Snapshot(diff);
            await Task.Run(() => Osm.Save(path, snapshot, diff));
            if (!diff)
            {
                Doc.Saved = state;
                documentName = Path.GetFileName(path);
                Counts();
            }
            Status((diff ? "Exported " : "Saved ") + Path.GetFileName(path));
        }
        catch (Exception e)
        {
            Status("Save failed · " + e.Message);
        }
        finally
        {
            busy = false;
        }
    }
}
