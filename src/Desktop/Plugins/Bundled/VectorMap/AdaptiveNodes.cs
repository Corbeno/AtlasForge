using System.Runtime.InteropServices;
using Silk.NET.OpenGLES;

namespace AtlasForge;

// One screen-space batch across all visible cells, including their shared edges.
internal sealed class AdaptiveNodes
{
    public float SizeScale { get; private set; }
    const int Bucket = 8;
    readonly Dictionary<(int, int), int> heads = new();
    readonly List<int> next = new();
    readonly List<Stroke> points = new();
    float spacing;
    float fade;
    public IReadOnlyList<Stroke> Points => points;
    public int VertexCount { get; private set; }

    public void Begin(double detail)
    {
        heads.Clear();
        next.Clear();
        points.Clear();
        VertexCount = 0;
        float reduction = (float)Math.Clamp(1 - detail, 0, 1);
        SizeScale = 1 - reduction * 0.56f;
        spacing = Bucket * reduction;
        fade = 0.65f * reduction;
    }

    public void Add(Stroke stroke, float x, float y)
    {
        if (spacing == 0)
        {
            points.Add(stroke with { X = x, Y = y, X2 = x, Y2 = y });
            if (stroke.Dash == -1)
                VertexCount++;
            return;
        }
        int col = (int)Math.Floor(x / Bucket);
        int row = (int)Math.Floor(y / Bucket);
        float nearest = Bucket * Bucket;
        for (int i = col - 1; i <= col + 1; i++)
        for (int j = row - 1; j <= row + 1; j++)
        {
            for (int k = heads.GetValueOrDefault((i, j), -1); k >= 0; k = next[k])
            {
                var dx = points[k].X - x;
                var dy = points[k].Y - y;
                nearest = Math.Min(nearest, dx * dx + dy * dy);
                if (nearest <= spacing * spacing * 0.64f)
                    return;
            }
        }

        // Fade in over the last fifth of the spacing interval. Point strokes
        // have no dash phase, so a negative phase carries the fade to line.frag.
        var visibility = Math.Clamp((MathF.Sqrt(nearest) / spacing - 0.8f) * 5, 0, 1);
        next.Add(heads.GetValueOrDefault((col, row), -1));
        heads[(col, row)] = points.Count;
        points.Add(stroke with { X = x, Y = y, X2 = x, Y2 = y, Distance = (1 - fade) * visibility - 1 });
        if (stroke.Dash == -1)
            VertexCount++;
    }

    public unsafe void Upload(GL gl, uint buffer)
    {
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, buffer);
        fixed (Stroke* data = CollectionsMarshal.AsSpan(points))
            gl.BufferData(
                BufferTargetARB.ArrayBuffer,
                (nuint)(points.Count * sizeof(Stroke)),
                data,
                BufferUsageARB.StreamDraw
            );
    }
}
