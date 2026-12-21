namespace AtlasForge;

/// <summary>Draws vector fills and strokes.</summary>
public sealed class VectorMapPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.AreaPriority("vector.buildings", 0, f => Osm.IsBuilding(f) ? 100 : null);
        p.MapStyle("vector.default", 0, Cartography.Default);
        Func<Shape, FeatureStyle> style = null!;
        MeshLayer[] extra = [];
        p.On(EditorEvent.Starting, e =>
        {
            style = e.StyleResolver();
            extra = e.MeshLayers.ToArray();
            e.Map.BuildMesh = (cell, items) => Mesh.Build(cell, items, style, extra);
        });
        var stats = Ui.T("", UiMetrics.SmallFont, Theme.Muted);
        p.Add("vector.count", UiSlot.Status, _ => stats, 10);
        void Count(Editor e) => stats.Text = $"{e.Doc.Index.Shapes.Count:N0} objects";
        p.On(EditorEvent.Ready, Count);
        p.On(EditorEvent.DocumentChanged, Count);
        p.On(EditorEvent.DocumentReplaced, Count);
        IVertexDisplay? vertices = null;
        IBackgroundLayer[] layers = [];
        p.On(EditorEvent.Ready, e =>
        {
            // A later provider may have failed during initialization.
            style = e.StyleResolver();
            extra = e.MeshLayers.ToArray();
            layers = e.GetServices<IBackgroundLayer>().Values.ToArray();
            vertices = e.GetService<IVertexDisplay>();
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
        p.RenderPass("fill", 200, () => new FillPass(() => layers.Any(l => l.Active)), "fill", "line");
        p.RenderPass("line", 300, () => new StrokePass(() => vertices?.Nodes == true, () => extra), "line");
    }
}
