using System.Numerics;
using Silk.NET.OpenGLES;

namespace AtlasForge;

internal sealed class FillPass(Func<bool> background) : VectorPass
{
    internal readonly record struct Vertex(Fill Fill, float Start, float End, float Span);

    // Store boundary segments separately from the triangles so internal diagonals
    // never show up as borders. Long rings have a box before each block of edges.
    internal static (Vertex[] Vertices, Vector4[] Edges) Build(Cell cell, Mesh mesh)
    {
        const int block = 16; // Matches fill.frag.
        var vertices = new Vertex[mesh.Fills.Length];
        var edges = new List<Vector4>();
        var origin = cell.Origin;
        int vertex = 0;
        foreach (var (area, end) in mesh.FillRings)
        {
            int start = edges.Count;
            var points = area.Points;
            for (int i = 1; i < points.Length; i += block)
            {
                int stop = Math.Min(i + block, points.Length);
                if (points.Length - 1 > block)
                {
                    int box = edges.Count;
                    edges.Add(default);
                    var low = new Vector2(float.PositiveInfinity);
                    var high = new Vector2(float.NegativeInfinity);
                    for (int j = i - 1; j < stop; j++)
                    {
                        var point = points[j] - origin;
                        var p = new Vector2((float)point.X, (float)point.Y);
                        low = Vector2.Min(low, p);
                        high = Vector2.Max(high, p);
                    }
                    edges[box] = new(low, high.X, high.Y);
                }
                for (int j = i; j < stop; j++)
                {
                    var a = points[j - 1] - origin;
                    var b = points[j] - origin;
                    edges.Add(new((float)a.X, (float)a.Y, (float)b.X, (float)b.Y));
                }
            }
            float span = (float)Math.Min(area.Box.Width, area.Box.Height);
            for (; vertex < end; vertex++)
                vertices[vertex] = new(mesh.Fills[vertex], start, edges.Count, span);
        }
        for (; vertex < vertices.Length; vertex++)
            vertices[vertex] = new(mesh.Fills[vertex], 0, 0, 0);
        return (vertices, edges.ToArray());
    }

    protected override unsafe GpuChunk CreateChunk(Cell cell, Mesh mesh)
    {
        var outlines = Upload(mesh.AreaOutlines);
        if (mesh.Fills.Length == 0)
            return new(mesh, 0, OutlineBuffer: outlines);
        var (vertices, edges) = Build(cell, mesh);
        int width = Math.Clamp(edges.Length, 1, 2048);
        int height = Math.Max(1, (edges.Length + width - 1) / width);
        Array.Resize(ref edges, width * height);
        var texture = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, texture);
        gl.TexParameter(
            TextureTarget.Texture2D,
            TextureParameterName.TextureMinFilter,
            (int)TextureMinFilter.Nearest
        );
        gl.TexParameter(
            TextureTarget.Texture2D,
            TextureParameterName.TextureMagFilter,
            (int)TextureMagFilter.Nearest
        );
        fixed (Vector4* data = edges)
            gl.TexImage2D(
                TextureTarget.Texture2D,
                0,
                InternalFormat.Rgba32f,
                (uint)width,
                (uint)height,
                0,
                PixelFormat.Rgba,
                PixelType.Float,
                data
            );
        return new(mesh, Upload(vertices), texture, outlines);
    }

    readonly List<(int Priority, bool Outline, int CellIndex, int First, int Count)> batches = new();

    protected override unsafe void DrawVisible(RenderFrame frame)
    {
        // Complete fills and outlines for one priority across all cells before the next.
        batches.Clear();
        for (int i = 0; i < draw.Count; i++)
        {
            var mesh = draw[i].Gpu.Source;
            int fill = 0;
            int outline = 0;
            void Add(int priority, int fillEnd, int outlineEnd)
            {
                if (fillEnd > fill)
                    batches.Add((priority, false, i, fill, fillEnd - fill));
                if (outlineEnd > outline)
                    batches.Add((priority, true, i, outline, outlineEnd - outline));
                fill = fillEnd;
                outline = outlineEnd;
            }
            foreach (var layer in mesh.AreaLayers)
                Add(layer.Priority, layer.FillEnd, layer.OutlineEnd);
            if (mesh.AreaLayers.Length == 0)
                Add(0, mesh.Fills.Length, mesh.AreaOutlines.Length);
        }
        batches.Sort();
        bool? strokes = null;
        int loc = 0;
        float weight = StrokeWeight;
        foreach (var (_, outline, index, first, count) in batches)
        {
            if (strokes != outline)
            {
                loc = outline ? BeginStrokes(frame.Programs["line"]) : BeginFills(frame.Programs["fill"]);
                strokes = outline;
            }
            var (cell, chunk) = draw[index];
            Transform(loc, cell, outline ? weight : 1);
            if (outline)
                DrawStrokes(chunk.OutlineBuffer, first, count);
            else
            {
                gl.BindTexture(TextureTarget.Texture2D, chunk.Texture);
                gl.BindBuffer(BufferTargetARB.ArrayBuffer, chunk.Buffer);
                uint stride = (uint)sizeof(Vertex);
                gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
                gl.VertexAttribPointer(1, 4, VertexAttribPointerType.UnsignedByte, true, stride, (void*)8);
                gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
                gl.DrawArrays(PrimitiveType.Triangles, first, (uint)count);
            }
            frame.Map.Draws++;
        }
        gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    int BeginFills(uint program)
    {
        for (uint i = 0; i < 4; i++)
            gl.VertexAttribDivisor(i, 0);
        gl.DisableVertexAttribArray(3);
        gl.EnableVertexAttribArray(0);
        gl.EnableVertexAttribArray(1);
        gl.EnableVertexAttribArray(2);
        int loc = Begin(program);
        gl.Uniform1(gl.GetUniformLocation(program, "opacity"), background() ? 0.2f : 1f);
        gl.Uniform1(
            gl.GetUniformLocation(program, "inset"),
            (float)(RenderMetrics.AreaInset(Camera.Zoom) / Camera.Scale)
        );
        gl.Uniform1(gl.GetUniformLocation(program, "edges"), 0);
        return loc;
    }
}
