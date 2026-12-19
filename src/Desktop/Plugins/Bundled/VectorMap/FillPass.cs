using Silk.NET.OpenGLES;

namespace AtlasForge;

internal sealed class FillPass(Func<bool> background) : VectorPass<Fill>("fill")
{
    protected override Fill[] Vertices(Mesh mesh) => mesh.Fills;

    protected override unsafe void DrawVisible(MapRenderer map, uint fillProgram)
    {
        gl.EnableVertexAttribArray(0);
        gl.EnableVertexAttribArray(1);
        int loc = Begin(fillProgram);
        gl.Uniform1(gl.GetUniformLocation(fillProgram, "opacity"), background() ? 0.2f : 1f);
        foreach (var (c, g) in draw)
        {
            if (g.Buffer == 0)
                continue;
            Transform(loc, c, 1);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, g.Buffer);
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
            map.Draws++;
        }
    }
}
