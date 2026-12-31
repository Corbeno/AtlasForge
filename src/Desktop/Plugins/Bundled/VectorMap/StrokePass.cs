using System.Runtime.CompilerServices;
using Silk.NET.OpenGLES;

namespace AtlasForge;

internal sealed class StrokePass(
    Func<IVertexDisplay?> nodes,
    Func<MeshLayer[]> extra,
    NodeIcons icons,
    VisibleChunks visible
) : VectorPass(visible)
{
    readonly AdaptiveNodes adaptive = new();
    uint pointBuffer;
    Avalonia.Point batchCenter;
    (long Version, long Icons, Avalonia.Size Size, double Zoom, double Detail)? batchKey;

    public override void Release(GL gl)
    {
        if (pointBuffer != 0)
            gl.DeleteBuffer(pointBuffer);
        base.Release(gl);
    }

    void PrepareNodes(double detail)
    {
        batchCenter = Camera.Center;
        adaptive.Begin(detail, Camera.Size);
        float scale = (float)Camera.Scale;
        // Give larger junction and amenity symbols first choice within each layer.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void Collect(StrokeLayer layer, float threshold, bool large)
        {
            int index = (int)layer;
            foreach (var (cell, chunk) in draw)
            {
                var mesh = chunk.Source;
                if (mesh.Starts.Length <= index + 1 || mesh.Starts[index] == mesh.Starts[index + 1])
                    continue;
                var origin = Camera.Screen(cell.Origin);
                for (int i = mesh.Starts[index]; i < mesh.Starts[index + 1]; i++)
                {
                    var point = mesh.Lines[i];
                    if ((point.Width >= threshold) != large)
                        continue;
                    if (layer == StrokeLayer.TaggedPoint && icons.ReplacesDot(cell, i - mesh.Starts[index]))
                        continue;
                    float x = (float)origin.X + point.X * scale;
                    float y = (float)origin.Y + point.Y * scale;
                    adaptive.Add(point, x, y);
                }
            }
        }
        if (detail < 1)
        {
            Collect(StrokeLayer.Vertex, RenderMetrics.SharedVertexWidth, true);
            Collect(StrokeLayer.Vertex, RenderMetrics.SharedVertexWidth, false);
        }
        Collect(StrokeLayer.TaggedPoint, RenderMetrics.AmenityWidth, true);
        Collect(StrokeLayer.TaggedPoint, RenderMetrics.AmenityWidth, false);
        if (adaptive.Points.Count == 0)
            return;
        if (pointBuffer == 0)
            pointBuffer = gl.GenBuffer();
        adaptive.Upload(gl, pointBuffer);
    }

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
        var display = nodes();
        var detail = display == null ? 1d : display.NodeDetail(Camera.Zoom);
        bool thin = detail is < 1 && Camera.Zoom >= Camera.EditingZoom;
        bool batchPoints = icons.Update(map) || thin;
        Avalonia.Point offset = default;
        if (batchPoints)
        {
            var key = (
                VisibleVersion,
                icons.ReplacementVersion,
                Camera.Size,
                Camera.Zoom,
                detail.GetValueOrDefault()
            );
            offset = (batchCenter - Camera.Center) * Camera.Scale;
            if (
                batchKey != key
                || Math.Abs(offset.X) > AdaptiveNodes.PanMargin
                || Math.Abs(offset.Y) > AdaptiveNodes.PanMargin
            )
            {
                PrepareNodes(detail.GetValueOrDefault());
                batchKey = key;
                offset = default;
            }
        }
        foreach (var layer in order)
        {
            if (
                layer >= Mesh.Layers
                    ? Camera.Zoom < custom[layer - Mesh.Layers].MinZoom
                        || Camera.Zoom > custom[layer - Mesh.Layers].MaxZoom
                    : !RenderMetrics.IsVisibleAtZoom((StrokeLayer)layer, Camera.Zoom, display != null)
            )
                continue;
            if ((StrokeLayer)layer is StrokeLayer.Vertex or StrokeLayer.TaggedPoint)
            {
                if (detail == null)
                    continue;
                if (thin || (batchPoints && layer == (int)StrokeLayer.TaggedPoint))
                {
                    bool vertex = layer == (int)StrokeLayer.Vertex;
                    int first = vertex ? 0 : adaptive.VertexCount;
                    int length = (vertex ? adaptive.VertexCount : adaptive.Points.Count) - first;
                    if (length > 0)
                    {
                        gl.Uniform4(loc, (float)offset.X, (float)offset.Y, 1f, weight * adaptive.SizeScale);
                        DrawStrokes(pointBuffer, first, length);
                        map.Draws++;
                    }
                    continue;
                }
            }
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
