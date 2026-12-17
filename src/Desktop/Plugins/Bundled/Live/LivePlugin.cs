using Avalonia.Controls;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Connects the current view to map downloads and the pause button.</summary>
internal sealed class LivePlugin : IAtlasPlugin
{
    Editor editor = null!;
    Button live = null!;

    public void Configure(PluginBuilder p)
    {
        p.Command("New", _ => NewLive());
        p.Command("Live", _ => ToggleLive());
        p.Add(
            "new",
            UiSlot.HeaderLeft,
            e => Btn("", () => e.Run("New"), "plus", "New live map", flat: true),
            10
        );
        p.Add("live", UiSlot.HeaderRight, _ => Row(6, live, Rule(true)), 10);
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            live = Btn("", () => e.Run("Live"), tip: "Pause or resume map tiles and editable data");
            e.OverviewEnabled = true;
            e.Downloads.Live = true;
            e.IsLocal = false;
            e.DocumentName = "Live map";
        });
        p.On(EditorEvent.DocumentReplaced, e => e.Downloads.Live = !e.IsLocal);
        p.On(EditorEvent.ViewChanged, e =>
        {
            e.OverviewTiles.Change(e.Camera.Overview, e.Downloads.Live);
            e.Downloads.ViewChanged();
        });
        p.On(EditorEvent.OverviewChanged, e =>
        {
            if (!e.Downloads.Live)
                e.Status("Downloads paused");
        });
        p.On(EditorEvent.StatusChanged, _ => UpdateLive());
        p.On(EditorEvent.ToolChanged, e =>
            e.Status(e.Downloads.Live ? "Live data enabled" : "Downloads paused")
        );
    }

    /// <summary>Updates the live button label and color to match the current download state.</summary>
    void UpdateLive()
    {
        live.Content = Row(
            7,
            Icon("globe", editor.Downloads.Live ? Mint : Muted),
            T(editor.Downloads.Live ? "Live data" : "Paused", 13, editor.Downloads.Live ? Mint : Muted, true)
        );
    }

    /// <summary>Starts a blank live map at editing zoom after checking for unsaved work.</summary>
    async void NewLive()
    {
        if (editor.IsBusy || !await editor.MayDiscard())
            return;
        editor.Replace(new(), "Live map", true);
        editor.Camera.Zoom = Math.Max(MapDefaults.DetailZoom, editor.Camera.Zoom);
        editor.View();
    }

    /// <summary>Leaves local mode, switches live downloads on or off and refreshes the map.</summary>
    void ToggleLive()
    {
        editor.IsLocal = false;
        editor.Downloads.Live = !editor.Downloads.Live;
        editor.Status(editor.Downloads.Live ? "Live data enabled" : "Downloads paused");
        editor.View();
    }
}
