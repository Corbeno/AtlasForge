using Avalonia.Controls;
using Avalonia.Layout;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Connects the current view to map downloads and the pause button.</summary>
public sealed class LivePlugin : IAtlasPlugin, IDataSource, ITileSource, IFeatureLoader
{
    internal Downloader Downloads = null!;
    internal readonly FeatureHistory History = new();
    internal Overview Tiles = null!;
    readonly TextBlock progress = T("", UiMetrics.SmallFont, Muted);
    public bool Online
    {
        get => Downloads?.Live == true;
        set => Downloads.Live = value;
    }

    /// <inheritdoc/>
    public Func<Avalonia.Point, bool> CaptureCoverage()
    {
        var tiles = Downloads.Loaded;
        return point =>
            tiles.Contains(
                new((int)(point.X / MapDefaults.TilePixels), (int)(point.Y / MapDefaults.TilePixels))
            );
    }

    public void Reset() => Downloads.Reset(false);

    Task IFeatureLoader.LoadAsync(Key key, CancellationToken token)
    {
        if (editor.IsLocal || editor.DataSource != this)
            throw new InvalidOperationException("Open a live map to download objects.");
        return Downloads.LoadObject(key, token);
    }

    void ITileSource.Deactivate() => Tiles.Change(false, false);

    public bool IsReady => Tiles.Ready == Tiles.Total;

    public bool UseOverview(Camera camera) => camera.Zoom < Camera.EditingZoom;

    void IDataSource.ViewChanged(Editor e)
    {
        if (!e.IsLocal)
            Downloads.ViewChanged();
    }

    void ITileSource.ViewChanged(Editor e) =>
        Tiles.Change(e.Camera.Overview, !PluginHost.Args.Contains("--offline"));

    public void Draw(Editor e, Avalonia.Media.DrawingContext context) =>
        Tiles.Draw(context, TopLevel.GetTopLevel(e)?.RenderScaling ?? 1);

    Editor editor = null!;
    Button live = null!;
    readonly Border toast = new()
    {
        IsVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new(12, 60),
    };
    string? tileError;
    bool dismissed;

    void TileErrorChanged(string? error)
    {
        tileError = error;
        UpdateToast();
    }

    void UpdateToast()
    {
        var paused = Downloads.Error != null;
        var details = Downloads.Error ?? tileError;
        if (details == null)
        {
            toast.IsVisible = false;
            dismissed = false;
            return;
        }
        if (dismissed && !paused)
            return;
        var title = paused ? "Live data paused" : "Map tiles unavailable";
        if (paused)
            details += "\n\nClick Paused to resume downloads.";
        var show = Btn("", () => _ = editor.Alert(title, details), flat: true);
        show.Content = Row(10, Icon("globe", Warn), T(title, 13, Warn, true), T("View details", 13, Mint));
        var close = Btn(
            "x",
            () =>
            {
                dismissed = true;
                toast.IsVisible = false;
            },
            tip: "Dismiss",
            flat: true
        );
        toast.Child = Card(Row(4, show, close), pad: 4);
        toast.IsVisible = true;
    }

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.DataSource(this);
        p.Service<IFeatureLoader>(this);
        History.Register(p);
        p.TileSource(this);
        p.Add("live.error", UiSlot.Map, _ => toast, 1000);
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
            Tiles.ErrorChanged += TileErrorChanged;
            Downloads = new(e.Camera, e.MergeAsync);
            Downloads.LiveChanged += UpdateLive;
        });
        // Later providers can fail during startup. Resolve the winner after initialization.
        p.On(EditorEvent.Ready, e =>
        {
            live.IsVisible = e.DataSource == this;
            if (!live.IsVisible)
                Downloads.Live = false;
            else if (Downloads.Live)
            {
                e.IsLocal = false;
                e.DocumentName = "Live map";
            }
            UpdateLive();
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
            if (Tiles != null)
            {
                Tiles.ErrorChanged -= TileErrorChanged;
                Tiles.Dispose();
            }
        });
    }

    /// <summary>Updates the live button label and color to match the current download state.</summary>
    void UpdateLive()
    {
        UpdateToast();
        ToolTip.SetTip(
            live,
            Downloads.Error
                ?? "Pause or resume editable OpenStreetMap data. Map tiles and satellite imagery keep loading."
        );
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
