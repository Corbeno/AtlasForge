using Silk.NET.OpenGLES;

namespace AtlasForge;

internal sealed class StrokePass(Func<bool> nodes, Func<MeshLayer[]> extra) : VectorPass<Stroke>("line")
{
    MeshLayer[]? previous;
    int[] order = [];

    protected override Stroke[] Vertices(Mesh mesh) => mesh.Lines;

    protected override unsafe void DrawVisible(MapRenderer map, uint lineProgram)
    {
        int loc = Begin(lineProgram);
        for (uint i = 0; i < 4; i++)
        {
            gl.EnableVertexAttribArray(i);
            gl.VertexAttribDivisor(i, 1);
        }
        float weight = (float)Math.Clamp(Math.Pow(Camera.Scale / 4, 0.4), 0.28, 1.1);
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
