using Avalonia.Controls;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Connects the current view to map downloads and the pause button.</summary>
public sealed class LivePlugin : IAtlasPlugin
{
    Editor editor = null!;
    Button live = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.Command("Live", _ => ToggleLive());
        p.Add("live", UiSlot.HeaderRight, _ => Row(6, live, Rule(true)), 10);
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            live = Btn("", () => e.Run("Live"));
            e.OverviewEnabled = true;
            e.Downloads.Live = true;
            UpdateLive();
            e.Downloads.LiveChanged += UpdateLive;
            e.IsLocal = false;
            e.DocumentName = "Live map";
        });
        p.On(EditorEvent.DocumentReplaced, e => e.Downloads.Live = !e.IsLocal);
        p.On(EditorEvent.ViewChanged, e =>
        {
            e.OverviewTiles.Change(e.Camera.Overview, e.Downloads.Live);
            e.Downloads.ViewChanged();
        });
        p.On(EditorEvent.Closed, e => e.Downloads.LiveChanged -= UpdateLive);
    }

    /// <summary>Updates the live button label and color to match the current download state.</summary>
    void UpdateLive()
    {
        ToolTip.SetTip(live, editor.Downloads.Error ?? "Pause or resume map tiles and editable data");
        live.Content = Row(
            7,
            Icon("globe", editor.Downloads.Live ? Mint : Muted),
            T(editor.Downloads.Live ? "Live data" : "Paused", 13, editor.Downloads.Live ? Mint : Muted, true)
        );
    }

    /// <summary>Leaves local mode, switches live downloads on or off and refreshes the map.</summary>
    void ToggleLive()
    {
        editor.IsLocal = false;
        editor.Downloads.Live = !editor.Downloads.Live;
        editor.View();
    }
}
