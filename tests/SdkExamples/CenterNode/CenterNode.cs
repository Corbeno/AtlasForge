using AtlasForge;
using AtlasForge.Core;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin("example.center", "Move node to view center", "1.0.0")]

public sealed class CenterNode : IAtlasPlugin
{
    public void Configure(PluginBuilder plugin) => plugin.Command("example.center", editor =>
        {
            if (
                editor.Selection.Count == 1
                && editor.Selected is { Type: Kind.Node } key
                && editor.Doc.Find(key) is { } node
                && node.Position != editor.Camera.Center
            )
                editor.Commit([node with { Position = editor.Camera.Center }], key, origin: "example.center");
        });
}
