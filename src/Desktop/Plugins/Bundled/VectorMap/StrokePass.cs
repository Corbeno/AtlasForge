using Silk.NET.OpenGLES;

namespace AtlasForge;

internal sealed class StrokePass(Func<bool> nodes, Func<MeshLayer[]> extra) : VectorPass
{
    MeshLayer[]? previous;
    int[] order = [];

    protected override GpuChunk CreateChunk(Cell cell, Mesh mesh) => new(mesh, Upload(mesh.Lines));

    protected override void DrawVisible(RenderFrame frame)
    {
        var map = frame.Map;
        int loc = BeginStrokes(frame.Programs["line"]);
        float weight = StrokeWeight;
        var custom = extra();
        if (previous != custom)
        {
            previous = custom;
            order = Enumerable
                .Range(0, Mesh.Layers + custom.Length)
                .OrderBy(i => i < Mesh.Layers ? i * 100 : custom[i - Mesh.Layers].Order)
                .ToArray();
        }
        foreach (var layer in order)
        {
            if (
                layer >= Mesh.Layers
                    ? Camera.Zoom < custom[layer - Mesh.Layers].MinZoom
                        || Camera.Zoom > custom[layer - Mesh.Layers].MaxZoom
                    : !RenderMetrics.IsVisibleAtZoom((StrokeLayer)layer, Camera.Zoom, nodes())
            )
                continue;
            foreach (var (c, g) in draw)
            {
                var starts = g.Source.Starts;
                if (layer + 1 >= starts.Length)
                    continue;
                int count = starts[layer + 1] - starts[layer];
                if (count == 0)
                    continue;
                Transform(loc, c, weight);
                DrawStrokes(g.Buffer, starts[layer], count);
                map.Draws++;
            }
        }
    }
}
