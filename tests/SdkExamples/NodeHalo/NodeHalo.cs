using AtlasForge;
using AtlasForge.Core;
using Avalonia;
using Avalonia.Media;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin("example.halo", "Selected node halo", "1.0.0")]

public sealed class NodeHalo : IAtlasPlugin
{
    public void Configure(PluginBuilder plugin)
    {
        var pen = new Pen(Brushes.Orange, 2);
        plugin.Overlay(
            "example.halo",
            100,
            (editor, context) =>
            {
                if (Center(editor) is { } center)
                    context.DrawEllipse(null, pen, center, 12, 12);
            },
            (editor, point) =>
                Center(editor) is { } center && double.Hypot(point.X - center.X, point.Y - center.Y) <= 12
                    ? editor.Selected
                    : null
        );
    }

    static Point? Center(Editor editor) =>
        editor.Selected is { Type: Kind.Node } key && editor.Doc.Find(key) is { } node
            ? editor.Camera.Screen(node.Position)
            : null;
}
