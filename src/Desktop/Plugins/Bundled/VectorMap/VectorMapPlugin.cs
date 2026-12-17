namespace AtlasForge;

internal sealed class VectorMapPlugin : IAtlasPlugin
{
    public void Configure(PluginBuilder p)
    {
        BundledPlugins.RegisterShader(p, "fill");
        BundledPlugins.RegisterShader(p, "line");
        p.RenderPass("fill", 200, () => new FillPass(), "fill");
        p.RenderPass("line", 300, () => new StrokePass(), "line");
    }
}
