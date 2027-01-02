using System.Numerics;
using Silk.NET.OpenGLES;

namespace AtlasForge;

internal sealed class FillPass(Func<bool> background, VisibleChunks visible) : VectorPass(visible)
{
    // A power-of-two row width lets the shader find each edge without division.
    // If this width changes, update the mask and shift in fill.frag's readEdge too.
    const int EdgeRowWidth = 1 << 11;

    protected override unsafe GpuChunk CreateChunk(Cell cell, Mesh mesh)
    {
        var outlines = Upload(mesh.AreaOutlines);
        if (mesh.Fills.Length == 0)
            return new(mesh, 0, OutlineBuffer: outlines);
        var (vertices, edges) = (mesh as PreparedMesh)?.Buffers ?? FillBuffers.Build(cell, mesh);
        int width = Math.Clamp(edges.Length, 1, EdgeRowWidth);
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

    readonly List<(int Priority, bool Outline, int CellIndex, int First, int Count, int Layer)> batches =
        new();

    readonly PatternTextures patterns = new();
    GpuChunk? temporary;

    public override void Release(GL gl)
    {
        if (temporary != null)
            DeleteChunk(temporary);
        patterns.Release(gl);
        base.Release(gl);
    }

    long batchVersion = -1;

    void PreparePreview()
    {
        var area =
            Preview is { } p && (p.Mesh.Fills.Length > 0 || p.Mesh.AreaOutlines.Length > 0) ? Preview : null;
        if (!ReferenceEquals(temporary?.Source, area?.Mesh))
        {
            if (temporary != null)
                DeleteChunk(temporary);
            temporary = area is { } item ? CreateChunk(item.Cell, item.Mesh) : null;
            batchVersion = -1;
        }
        if (temporary != null && area is { } current)
            draw.Add((current.Cell, temporary));
    }

    void BuildBatches()
    {
        // Complete fills and outlines for one priority across all cells before the next.
        batches.Clear();
        for (int i = 0; i < draw.Count; i++)
        {
            var mesh = draw[i].Gpu.Source;
            int fill = 0;
            int outline = 0;
            void Add(int priority, int fillEnd, int outlineEnd, int layer)
            {
                if (fillEnd > fill)
                    batches.Add((priority, false, i, fill, fillEnd - fill, layer));
                // Outlines do not sample fill patterns. Keep one range per consecutive priority.
                if (
                    outlineEnd > outline
                    && (
                        layer < 0
                        || layer + 1 == mesh.AreaLayers.Length
                        || mesh.AreaLayers[layer + 1].Priority != priority
                    )
                )
                {
                    batches.Add((priority, true, i, outline, outlineEnd - outline, layer));
                    outline = outlineEnd;
                }
                fill = fillEnd;
            }
            for (int j = 0; j < mesh.AreaLayers.Length; j++)
            {
                var layer = mesh.AreaLayers[j];
                Add(layer.Priority, layer.FillEnd, layer.OutlineEnd, j);
            }
            if (mesh.AreaLayers.Length == 0)
                Add(0, mesh.Fills.Length, mesh.AreaOutlines.Length, -1);
        }
        batches.Sort();
        batchVersion = VisibleVersion;
    }

    protected override unsafe void DrawVisible(RenderFrame frame)
    {
        PreparePreview();
        if (batchVersion != VisibleVersion)
            BuildBatches();
        bool? strokes = null;
        int loc = 0;
        float weight = StrokeWeight;
        patterns.Begin(gl, frame.Programs["fill"], background());
        foreach (var (_, outline, index, first, count, layer) in batches)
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
                patterns.Bind(gl, layer < 0 ? null : chunk.Source.AreaLayers[layer].Pattern);
                gl.BindTexture(TextureTarget.Texture2D, chunk.Texture);
                gl.BindBuffer(BufferTargetARB.ArrayBuffer, chunk.Buffer);
                uint stride = (uint)sizeof(FillVertex);
                gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
                gl.VertexAttribPointer(1, 4, VertexAttribPointerType.UnsignedByte, true, stride, (void*)8);
                gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, stride, (void*)12);
                gl.DrawArrays(PrimitiveType.Triangles, first, (uint)count);
            }
            frame.Map.Draws++;
        }
        patterns.End(gl);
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
        gl.Uniform1(gl.GetUniformLocation(program, "tile"), 1);
        gl.Uniform1(
            gl.GetUniformLocation(program, "inset"),
            (float)(VectorMetrics.AreaInset(Camera.Zoom) / Camera.Scale)
        );
        gl.Uniform1(gl.GetUniformLocation(program, "edges"), 0);
        return loc;
    }
}
