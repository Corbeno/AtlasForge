namespace AtlasForge;

/// <summary>Draws vector fills and strokes.</summary>
public sealed class VectorMapPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.EmbeddedShader(GetType().Assembly, "fill");
        p.EmbeddedShader(GetType().Assembly, "line");
        p.RenderPass("fill", 200, () => new FillPass(), "fill");
        p.RenderPass("line", 300, () => new StrokePass(), "line");
    }
}
