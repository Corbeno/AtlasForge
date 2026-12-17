using Silk.NET.OpenGLES;

namespace AtlasForge;

internal abstract class VectorPass<T>(string shader) : IRenderPass
    where T : unmanaged
{
    protected GL gl = null!;
    protected Camera Camera = null!;
    readonly Dictionary<Cell, GpuChunk> resident = new();
    protected readonly List<(Cell Cell, GpuChunk Gpu)> draw = new();

    protected record GpuChunk(Mesh Source, uint Buffer);

    protected abstract T[] Vertices(Mesh mesh);
    protected abstract void DrawVisible(MapRenderer map, uint program);

    public void Draw(RenderFrame frame)
    {
        if (frame.Map.Camera.Overview)
            return;
        gl = frame.Gl;
        Camera = frame.Map.Camera;
        PrepareVisibleChunks(frame.Map);
        DrawVisible(frame.Map, frame.Programs[shader]);
    }

    public void Release(GL gl)
    {
        foreach (var chunk in resident.Values)
            gl.DeleteBuffer(chunk.Buffer);
    }

    unsafe uint Upload(T[] data)
    {
        if (data.Length == 0)
            return 0;
        var buf = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, buf);
        fixed (T* p = data)
            gl.BufferData(
                BufferTargetARB.ArrayBuffer,
                (nuint)(data.Length * sizeof(T)),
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
                gl.DeleteBuffer(g.Buffer);
                resident.Remove(c);
            }
        foreach (var (c, m) in map.Scene)
        {
            if (!m.Bounds.Intersects(view))
                continue;
            if (!resident.TryGetValue(c, out var gpu))
                resident[c] = gpu = new(m, Upload(Vertices(m)));
            draw.Add((c, gpu));
        }
        draw.Sort((a, b) => b.Gpu.Source.Bounds.Width.CompareTo(a.Gpu.Source.Bounds.Width));
        map.Visible = draw.Count;
    }

    protected int Begin(uint prog)
    {
        gl.UseProgram(prog);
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
