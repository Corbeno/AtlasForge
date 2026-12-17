using Silk.NET.OpenGLES;

namespace AtlasForge;

internal sealed class StrokePass() : VectorPass<Stroke>("line")
{
    protected override Stroke[] Vertices(Mesh mesh) => mesh.Lines;

    internal static bool IsVisibleAtZoom(StrokeLayer layer, double zoom, bool nodes) =>
        layer switch
        {
            StrokeLayer.Vertex => nodes && zoom >= RenderMetrics.VertexZoom,
            StrokeLayer.TaggedPoint => zoom >= Camera.EditingZoom,
            StrokeLayer.Casing => zoom >= RenderMetrics.CasingZoom,
            _ => true,
        };

    protected override unsafe void DrawVisible(MapRenderer map, uint lineProgram)
    {
        int loc = Begin(lineProgram);
        for (uint i = 0; i < 4; i++)
        {
            gl.EnableVertexAttribArray(i);
            gl.VertexAttribDivisor(i, 1);
        }
        float weight = (float)Math.Clamp(Math.Pow(Camera.Scale / 4, 0.4), 0.28, 1.1);
        for (int layer = 0; layer < Mesh.Layers; layer++)
        {
            if (!IsVisibleAtZoom((StrokeLayer)layer, Camera.Zoom, map.Nodes))
                continue;
            foreach (var (c, g) in draw)
            {
                var starts = g.Source.Starts;
                int count = starts[layer + 1] - starts[layer];
                if (count == 0)
                    continue;
                Transform(loc, c, weight);
                gl.BindBuffer(BufferTargetARB.ArrayBuffer, g.Buffer);
                int stride = sizeof(Stroke);
                int offset = starts[layer] * stride;
                gl.VertexAttribPointer(
                    0,
                    4,
                    VertexAttribPointerType.Float,
                    false,
                    (uint)stride,
                    (void*)offset
                );
                gl.VertexAttribPointer(
                    1,
                    1,
                    VertexAttribPointerType.Float,
                    false,
                    (uint)stride,
                    (void*)(offset + 16)
                );
                gl.VertexAttribPointer(
                    2,
                    4,
                    VertexAttribPointerType.UnsignedByte,
                    true,
                    (uint)stride,
                    (void*)(offset + 20)
                );
                gl.VertexAttribPointer(
                    3,
                    2,
                    VertexAttribPointerType.Float,
                    false,
                    (uint)stride,
                    (void*)(offset + 24)
                );
                gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, (uint)count);
                map.Draws++;
            }
        }
    }
}
