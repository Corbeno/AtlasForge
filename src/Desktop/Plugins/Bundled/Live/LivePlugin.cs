using Avalonia.Controls;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Connects the current view to map downloads and the pause button.</summary>
public sealed class LivePlugin : IAtlasPlugin, IDataSource, ITileSource
{
    internal Downloader Downloads = null!;
    internal Overview Tiles = null!;
    readonly TextBlock progress = T("", UiMetrics.SmallFont, Muted);
    public bool Online
    {
        get => Downloads?.Live == true;
        set => Downloads.Live = value;
    }

    public void Reset() => Downloads.Reset(false);

    void ITileSource.Deactivate() => Tiles.Change(false, false);

    public bool IsReady => Tiles.Ready == Tiles.Total;

    public bool UseOverview(Camera camera) => camera.Zoom < Camera.EditingZoom;

    void IDataSource.ViewChanged(Editor e)
    {
        if (!e.IsLocal)
            Downloads.ViewChanged();
    }

    void ITileSource.ViewChanged(Editor e) => Tiles.Change(e.Camera.Overview, e.DataSource?.Online == true);

    public void Draw(Editor e, Avalonia.Media.DrawingContext context) =>
        Tiles.Draw(context, TopLevel.GetTopLevel(e)?.RenderScaling ?? 1);

    Editor editor = null!;
    Button live = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.DataSource(this);
        p.TileSource(this);
        p.Add("live.progress", UiSlot.Status, _ => progress, 30);
        p.On(EditorEvent.Tick, e =>
        {
            progress.IsVisible = e.Camera.Overview && e.TileSource == this;
            progress.Text = $"Map  ·  {Tiles.Ready}/{Tiles.Total}";
        });
        p.Command("Live", _ => ToggleLive());
        p.Add("live", UiSlot.HeaderRight, _ => Row(6, live, Rule(true)), 10);
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            live = Btn("", () => e.Run("Live"));
            Tiles = new(e.Camera, e.Surface.InvalidateVisual, PluginHost.Log);
            Downloads = new(e.Camera, e.MergeAsync);
            Downloads.LiveChanged += UpdateLive;
            if (e.DataSource != this)
            {
                live.IsVisible = false;
                Downloads.Live = false;
                return;
            }
            Downloads.Live = true;
            UpdateLive();
            e.IsLocal = false;
            e.DocumentName = "Live map";
        });
        p.On(EditorEvent.SourceChanged, e =>
        {
            live.IsVisible = e.DataSource == this;
            UpdateLive();
        });
        p.On(EditorEvent.DocumentReplaced, e =>
        {
            if (e.DataSource == this)
                Downloads.Live = !e.IsLocal;
        });
        p.On(EditorEvent.Closed, _ =>
        {
            if (Downloads != null)
            {
                Downloads.LiveChanged -= UpdateLive;
                Reset();
            }
            Tiles?.Dispose();
        });
    }

    /// <summary>Updates the live button label and color to match the current download state.</summary>
    void UpdateLive()
    {
        ToolTip.SetTip(live, Downloads.Error ?? "Pause or resume map tiles and editable data");
        live.Content = Row(
            7,
            Icon("globe", Downloads.Live ? Mint : Muted),
            T(Downloads.Live ? "Live data" : "Paused", 13, Downloads.Live ? Mint : Muted, true)
        );
    }

    /// <summary>Leaves local mode, switches live downloads on or off and refreshes the map.</summary>
    void ToggleLive()
    {
        if (editor.DataSource != this)
            return;
        editor.IsLocal = false;
        Downloads.Live = !Downloads.Live;
        editor.View();
    }
}
