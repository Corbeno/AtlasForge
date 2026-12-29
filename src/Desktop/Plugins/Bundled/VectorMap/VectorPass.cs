using Silk.NET.OpenGLES;

namespace AtlasForge;

internal abstract class VectorPass : IRenderPass
{
    protected GL gl = null!;
    protected Camera Camera = null!;
    float edgeFeather;
    readonly Dictionary<Cell, GpuChunk> resident = new();
    protected readonly List<(Cell Cell, GpuChunk Gpu)> draw = new();

    protected record GpuChunk(Mesh Source, uint Buffer, uint Texture = 0, uint OutlineBuffer = 0);

    protected abstract GpuChunk CreateChunk(Cell cell, Mesh mesh);
    protected abstract void DrawVisible(RenderFrame frame);

    public void Draw(RenderFrame frame)
    {
        if (frame.Map.Camera.Overview)
            return;
        gl = frame.Gl;
        Camera = frame.Map.Camera;
        // Extend each side of the edge by 0.6 physical pixels, in logical coordinates.
        edgeFeather = (float)(0.6 * Camera.Size.Width / frame.Width);
        PrepareVisibleChunks(frame.Map);
        DrawVisible(frame);
    }

    public virtual void Release(GL gl)
    {
        foreach (var chunk in resident.Values)
            DeleteChunk(chunk);
    }

    void DeleteChunk(GpuChunk chunk)
    {
        gl.DeleteBuffer(chunk.Buffer);
        if (chunk.OutlineBuffer != 0)
            gl.DeleteBuffer(chunk.OutlineBuffer);
        if (chunk.Texture != 0)
            gl.DeleteTexture(chunk.Texture);
    }

    protected unsafe uint Upload<TData>(TData[] data)
        where TData : unmanaged
    {
        if (data.Length == 0)
            return 0;
        var buf = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, buf);
        fixed (TData* p = data)
            gl.BufferData(
                BufferTargetARB.ArrayBuffer,
                (nuint)(data.Length * sizeof(TData)),
                p,
                BufferUsageARB.StaticDraw
            );
        return buf;
    }

    void PrepareVisibleChunks(MapRenderer map)
    {
        var view = Camera.View.Inflate(RenderMetrics.CullPadding / Camera.Scale);
        var keep = view.Inflate(RenderMetrics.ResidentPadding / Camera.Scale);
        draw.Clear();
        foreach (var (c, g) in resident)
            if (!g.Source.Bounds.Intersects(keep) || map.Scene.GetValueOrDefault(c) != g.Source)
            {
                DeleteChunk(g);
                resident.Remove(c);
            }
        foreach (var (c, m) in map.Scene)
        {
            if (!m.Bounds.Intersects(view))
                continue;
            if (!resident.TryGetValue(c, out var gpu))
                resident[c] = gpu = CreateChunk(c, m);
            draw.Add((c, gpu));
        }
        draw.Sort((a, b) => b.Gpu.Source.Bounds.Width.CompareTo(a.Gpu.Source.Bounds.Width));
        map.Visible = draw.Count;
    }

    protected float StrokeWeight => (float)Math.Clamp(Math.Pow(Camera.Scale / 4, 0.4), 0.28, 1.1);

    protected int BeginStrokes(uint program)
    {
        for (uint i = 0; i < 4; i++)
        {
            gl.EnableVertexAttribArray(i);
            gl.VertexAttribDivisor(i, 1);
        }
        return Begin(program);
    }

    protected unsafe void DrawStrokes(uint buffer, int first, int count)
    {
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, buffer);
        int stride = sizeof(Stroke);
        int offset = first * stride;
        gl.VertexAttribPointer(0, 4, VertexAttribPointerType.Float, false, (uint)stride, (void*)offset);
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
    }

    protected int Begin(uint prog)
    {
        gl.UseProgram(prog);
        gl.Uniform1(gl.GetUniformLocation(prog, "edgeFeather"), edgeFeather);
        gl.Uniform2(
            gl.GetUniformLocation(prog, "clip"),
            2f / (float)Camera.Size.Width,
            -2f / (float)Camera.Size.Height
        );
        return gl.GetUniformLocation(prog, "transform");
    }

    protected void Transform(int loc, Cell cell, float weight)
    {
        var p = Camera.Screen(cell.Origin);
        gl.Uniform4(loc, (float)p.X, (float)p.Y, (float)Camera.Scale, weight);
    }
}
