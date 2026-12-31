namespace AtlasForge;

/// <summary>Draws vector fills and strokes.</summary>
public sealed class VectorMapPlugin : IAtlasPlugin, IAreaStyle
{
    double IAreaStyle.Inset(double zoom) => VectorMetrics.AreaInset(zoom);

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        IBackgroundLayer[] layers = [];
        bool BackgroundActive() => layers.Any(l => l.Active);
        var relations = new RelationLayer();
        p.On(EditorEvent.Ready, e => relations.Attach(e.Doc));
        p.On(EditorEvent.DocumentReplaced, e => relations.Attach(e.Doc));
        p.On(EditorEvent.Closed, _ => relations.Attach(null));
        p.Service<IAreaStyle>(this);
        p.RelationGeometry("vector.areas", 0, RelationLayer.Geometry, workerSafe: true);
        p.EmbeddedShader(GetType().Assembly, "routes");
        p.RenderPass("vector.relations", 350, () => new RoutePass(relations), "routes");
        p.AreaPriority("vector.buildings", 0, Cartography.Priority, workerSafe: true);
        p.MapStyle("vector.default", 0, relations.Style);
        MeshLayer[] extra = [];
        p.MeshBuilder("vector.default", e =>
        {
            var style = e.StyleResolver();
            extra = e.MeshLayers.ToArray();
            return (cell, items) => NodeIcons.Build(cell, items, style, extra);
        });
        var stats = Ui.T("", UiMetrics.SmallFont, Theme.Muted);
        p.Add("vector.count", UiSlot.Status, _ => stats, 10);
        void Count(Editor e) => stats.Text = $"{e.Doc.Index.Shapes.Count:N0} objects";
        p.On(EditorEvent.Ready, Count);
        p.On(EditorEvent.DocumentChanged, Count);
        p.On(EditorEvent.DocumentReplaced, Count);
        IVertexDisplay? vertices = null;
        Editor? editor = null;
        (Cell Cell, Mesh Mesh)? Preview()
        {
            // A faulty tool must not disable the vector passes for the entire document.
            try
            {
                return editor?.PendingOperation?.PreviewMesh;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"Map preview failed: {ex.Message}");
                return null;
            }
        }
        var visible = new VisibleChunks(Preview);
        var icons = new NodeIcons(() => vertices);
        p.On(EditorEvent.Closed, _ => icons.Dispose());
        p.Overlay("vector.icons", 185, (e, dc) => icons.Draw(e, dc, Preview()?.Mesh), icons.Pick);
        p.On(EditorEvent.Ready, e =>
        {
            // A later provider may have failed during initialization.
            layers = e.GetServices<IBackgroundLayer>().Values.ToArray();
            vertices = e.GetService<IVertexDisplay>();
            editor = e;
        });
        var gpu = Ui.T("GPU", UiMetrics.SmallFont, Theme.Muted);
        p.Add("vector.gpu", UiSlot.Status, _ => gpu, 20);
        p.On(EditorEvent.Tick, e =>
        {
            gpu.IsVisible = !e.Camera.Overview;
            gpu.Text = e.Map.Device == null ? "GPU starting" : $"GPU  ·  {e.Map.Draws} draws";
            Avalonia.Controls.ToolTip.SetTip(gpu, e.Map.Device);
        });
        p.EmbeddedShader(GetType().Assembly, "fill");
        p.EmbeddedShader(GetType().Assembly, "line");
        p.RenderPass("fill", 200, () => new FillPass(BackgroundActive, visible), "fill", "line");
        p.RenderPass("line", 300, () => new StrokePass(() => vertices, () => extra, icons, visible), "line");
    }
}
