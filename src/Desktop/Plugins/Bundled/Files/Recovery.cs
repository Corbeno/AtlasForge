using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using static AtlasForge.Ui;

namespace AtlasForge;

public sealed partial class FilesPlugin
{
    internal string? recoveryFolder;
    RecoverySlot? active;
    RecoverySlot? writing;
    List<DocumentChange> pending = [];
    long persisted = -1;
    long retryAfter;
    long compactAfter;
    bool scheduled;
    bool warned;

    void ConfigureRecovery(PluginBuilder p)
    {
        if (!PluginHost.Args.Contains("--smoke"))
            recoveryFolder = Path.Combine(p.DataDirectory, "recovery");
        p.CommandAsync("files.recover", (e, _) => e.RunBusy(() => Recover(false)));
        p.OnDocumentChanged(
            (e, change) =>
            {
                if (recoveryFolder == null)
                    return;
                if (!e.Doc.Dirty)
                {
                    if (active != null)
                        Clear();
                    return;
                }
                // A full checkpoint already includes edits made before the initial capture.
                if (active != null && retryAfter == 0)
                    pending.Add(change with { AffectedKeys = [] });
                Schedule();
            }
        );
        p.On(EditorEvent.Tick, _ => Schedule());
        p.On(EditorEvent.DocumentSaved, e =>
        {
            if (!e.Doc.Dirty)
                Clear();
            else
            {
                // The file save changed the baseline without advancing the document revision.
                persisted = -1;
                pending.Clear();
                retryAfter = 0;
                Schedule();
            }
        });
        p.On(EditorEvent.DocumentReplaced, _ => Clear());
        p.On(EditorEvent.Closed, _ =>
        {
            recoveryFolder = null;
            Clear();
        });
    }

    void Clear()
    {
        pending.Clear();
        retryAfter = 0;
        persisted = -1;
        var old = active;
        active = null;
        if (old == null)
            return;
        try
        {
            old.Discard();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PluginHost.Log($"Could not remove recovery snapshot: {ex.Message}");
        }
        finally
        {
            if (old != writing)
                old.Dispose();
        }
    }

    void Schedule()
    {
        if (
            scheduled
            || writing != null
            || recoveryFolder == null
            || !editor.Doc.Dirty
            || Environment.TickCount64 < retryAfter
        )
            return;
        if (
            persisted == editor.Doc.Revision
            && !(active?.NeedsCheckpoint == true && Environment.TickCount64 >= compactAfter)
        )
            return;
        // Run after the edit updates the selection. Batch synchronous edits in the same UI turn.
        scheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            scheduled = false;
            if (recoveryFolder != null && editor.Doc.Dirty)
                _ = Flush(recoveryFolder);
        });
    }

    async Task Flush(string folder)
    {
        try
        {
            var slot = active ??= RecoverySlot.Create(folder);
            writing = slot;
            var revision = editor.Doc.Revision;
            var camera = editor.Camera;
            var info = new SessionInfo(
                editor.DocumentName,
                editor.IsLocal,
                camera.Center.X,
                camera.Center.Y,
                camera.Zoom,
                [.. editor.Selection],
                !editor.IsLocal && editor.DataSource?.Online == false
            );
            var batch = pending;
            pending = [];
            retryAfter = 0;
            if (batch.Count > 0 && batch[0].Revision == persisted + 1 && batch.Count == revision - persisted)
            {
                var prior = persisted;
                await Task.Run(() => slot.Append(info, batch));
                if (active == slot && persisted == prior)
                    persisted = revision;
            }
            else
            {
                var capture = editor.Doc.CaptureCheckpoint();
                // Set the expected revision before yielding. A save invalidates it, even during capture.
                persisted = revision;
                try
                {
                    await Task.Run(() => slot.Stage(info, capture));
                    if (active == slot && persisted == revision && editor.Doc.Dirty)
                    {
                        slot.Publish();
                        compactAfter = Environment.TickCount64 + 30_000;
                    }
                }
                finally
                {
                    slot.Cancel();
                }
            }
            warned = false;
        }
        catch (Exception ex)
        {
            if (active == writing)
            {
                persisted = -1;
                pending.Clear();
                retryAfter = Environment.TickCount64 + 5000;
                if (!warned && editor.IsVisible)
                {
                    warned = true;
                    await editor.Alert(
                        "Recovery snapshot failed",
                        $"Save your map manually. AtlasForge will retry automatically.\n\n{ex.Message}"
                    );
                }
            }
        }
        finally
        {
            var completed = writing;
            writing = null;
            if (completed != active)
                completed?.Dispose();
            Schedule();
        }
    }

    async Task Recover(bool startup)
    {
        try
        {
            if (recoveryFolder == null)
                return;
            var files = RecoverySlot.Available(recoveryFolder).ToArray();
            if (!startup && files.Length == 0)
                await editor.Alert("Recover session", "There are no interrupted sessions to restore.");
            foreach (var path in files)
            {
                RecoverySlot? slot = null;
                try
                {
                    slot = new(path);
                    SessionInfo? info = null;
                    try
                    {
                        info = slot.Describe();
                    }
                    catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
                    {
                        // Allow an unreadable snapshot to be explicitly discarded.
                    }
                    var choice = await Choose(info?.Name, RecoverySlot.LastWrite(path));
                    if (choice == Choice.Discard)
                    {
                        if (
                            await editor.Ask(
                                "Discard recovery snapshot?",
                                "This permanently deletes the recovery copy."
                            )
                        )
                            slot.Discard();
                        continue;
                    }
                    if (choice != Choice.Restore || info == null || !await editor.MayDiscard())
                        continue;

                    bool incomplete;
                    editor.IsEnabled = false;
                    try
                    {
                        var doc = await editor.LoadDocumentAsync(
                            (loaded, _) => info = slot.Read(loaded, info)
                        );
                        incomplete = slot.IncompleteTail;
                        editor.Camera.Center = new(info.X, info.Y);
                        editor.Camera.Zoom = info.Zoom;
                        // A connected map may have downloads paused. Avoid starting a request during Replace.
                        editor.Replace(doc, info.Name, !info.Local && !info.Paused);
                        if (!info.Local && info.Paused)
                        {
                            editor.IsLocal = false;
                            editor.View();
                        }
                        active = slot;
                        slot = null;
                        persisted = doc.Revision;
                        compactAfter = Environment.TickCount64 + 30_000;
                        editor.SelectMany(info.Selection.Where(key => doc.Find(key) != null));
                    }
                    finally
                    {
                        editor.IsEnabled = true;
                    }
                    if (incomplete)
                        await editor.Alert(
                            "Partially restored session",
                            "Some recovery data was incomplete or unreadable. AtlasForge restored the last complete edits. Check your map before saving."
                        );
                    return;
                }
                catch (Exception ex)
                {
                    await editor.Alert("Could not restore session", ex.Message);
                }
                finally
                {
                    slot?.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            await editor.Alert("Could not check recovery files", ex.Message);
        }
    }

    enum Choice
    {
        Later,
        Restore,
        Discard,
    }

    Task<Choice> Choose(string? name, DateTime time)
    {
        var window = new Window
        {
            Title = "Recover session",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Background = Theme.Panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var later = Btn("Later", () => window.Close(Choice.Later));
        later.IsCancel = true;
        var buttons = Row(8, Btn("Discard…", () => window.Close(Choice.Discard), flat: true), later);
        if (name != null)
            buttons.Children.Add(Btn("Restore", () => window.Close(Choice.Restore), accent: true));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var body = Col(
            14,
            T(
                name == null ? "Unreadable snapshot" : "Restore unsaved edits?",
                UiMetrics.TitleFont,
                Theme.Text,
                true
            ),
            Note(
                $"{name ?? "Unknown map"} · {time:g}\n\nChoose Later to keep this snapshot in File → Recover session."
            ),
            buttons
        );
        body.Margin = new(22);
        window.Content = body;
        return window.ShowDialog<Choice>(editor);
    }
}
