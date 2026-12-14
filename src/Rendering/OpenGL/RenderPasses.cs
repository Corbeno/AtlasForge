using Silk.NET.OpenGLES;

namespace AtlasForge.Rendering;

public sealed partial class MapRenderer
{
    int Begin(uint prog)
    {
        gl.UseProgram(prog);
        gl.Uniform2(
            gl.GetUniformLocation(prog, "clip"),
            2f / (float)Camera.Size.Width,
            -2f / (float)Camera.Size.Height
        );
        return gl.GetUniformLocation(prog, "transform");
    }

    void Transform(int loc, Cell cell, float weight)
    {
        var p = Camera.Screen(cell.Origin);
        gl.Uniform4(loc, (float)p.X, (float)p.Y, (float)Camera.Scale, weight);
    }

    unsafe void DrawFills()
    {
        gl.EnableVertexAttribArray(0);
        gl.EnableVertexAttribArray(1);
        gl.DisableVertexAttribArray(2);
        gl.DisableVertexAttribArray(3);
        gl.VertexAttribDivisor(0, 0);
        gl.VertexAttribDivisor(1, 0);
        int loc = Begin(fillProgram);
        gl.Uniform1(gl.GetUniformLocation(fillProgram, "opacity"), Imagery?.Active == true ? 0.2f : 1f);
        foreach (var (c, g) in draw)
        {
            if (g.Areas == 0)
                continue;
            Transform(loc, c, 1);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, g.Areas);
            gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, (uint)sizeof(Fill), (void*)0);
            gl.VertexAttribPointer(
                1,
                4,
                VertexAttribPointerType.UnsignedByte,
                true,
                (uint)sizeof(Fill),
                (void*)8
            );
            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)g.Source.Fills.Length);
            Draws++;
        }
    }

    internal static bool IsVisibleAtZoom(StrokeLayer layer, double zoom, bool nodes) =>
        layer switch
        {
            StrokeLayer.Vertex => nodes && zoom >= RenderMetrics.VertexZoom,
            StrokeLayer.TaggedPoint => zoom >= Camera.EditingZoom,
            StrokeLayer.Casing => zoom >= RenderMetrics.CasingZoom,
            _ => true,
        };

    unsafe void DrawStrokes()
    {
        int loc = Begin(lineProgram);
        gl.EnableVertexAttribArray(2);
        gl.EnableVertexAttribArray(3);
        for (uint i = 0; i < 4; i++)
            gl.VertexAttribDivisor(i, 1);
        float weight = (float)Math.Clamp(Math.Pow(Camera.Scale / 4, 0.4), 0.28, 1.1);
        for (int layer = 0; layer < Mesh.Layers; layer++)
        {
            if (!IsVisibleAtZoom((StrokeLayer)layer, Camera.Zoom, Nodes))
                continue;
            foreach (var (c, g) in draw)
            {
                var starts = g.Source.Starts;
                int count = starts[layer + 1] - starts[layer];
                if (count == 0)
                    continue;
                Transform(loc, c, weight);
                gl.BindBuffer(BufferTargetARB.ArrayBuffer, g.Strokes);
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
                Draws++;
            }
        }
    }
}
