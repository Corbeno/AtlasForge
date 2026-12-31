using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.OpenGLES;

namespace AtlasForge;

// One screen-space batch across all visible cells, including their shared edges.
internal sealed class AdaptiveNodes
{
    public float SizeScale { get; private set; }
    const int MaxSpacing = 8;
    int bucket;
    public const int PanMargin = 80;
    const int Coverage = PanMargin + 16;
    int[] heads = [];
    int stride;
    readonly int[] offsets = new int[9];
    Avalonia.Size size;
    readonly List<int> next = new();
    readonly List<Stroke> points = new();
    float spacing;
    float fade;
    public IReadOnlyList<Stroke> Points => points;
    public int VertexCount { get; private set; }

    public void Begin(double detail, Avalonia.Size viewport)
    {
        size = viewport;
        next.Clear();
        points.Clear();
        VertexCount = 0;
        float reduction = (float)Math.Clamp(1 - detail, 0, 1);
        SizeScale = 1 - reduction * 0.56f;
        spacing = MaxSpacing * reduction;
        fade = 0.65f * reduction;
        if (spacing == 0)
            return;
        // Leave an empty row and column on each side for the nine neighbor probes.
        bucket = Math.Max(3, (int)Math.Ceiling(spacing));
        int Cells(double span) => (int)((span + 2 * Coverage) / bucket) + 3;
        stride = Cells(viewport.Width);
        offsets[1] = -1;
        offsets[2] = 1;
        for (int i = 0; i < 3; i++)
        {
            offsets[3 + i] = offsets[i] - stride;
            offsets[6 + i] = offsets[i] + stride;
        }
        int length = checked(stride * Cells(viewport.Height));
        if (heads.Length < length)
            heads = new int[length];
        Array.Fill(heads, -1, 0, length);
    }

    // A single dense frame can make hundreds of thousands of these calls before tiering kicks in.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Add(Stroke stroke, float x, float y)
    {
        if (!(x >= -Coverage && x <= size.Width + Coverage && y >= -Coverage && y <= size.Height + Coverage))
            return;
        if (spacing == 0)
        {
            points.Add(stroke with { X = x, Y = y, X2 = x, Y2 = y });
            if (stroke.Dash == -1)
                VertexCount++;
            return;
        }
        int col = (int)(((double)x + Coverage) / bucket) + 1;
        int row = (int)(((double)y + Coverage) / bucket) + 1;
        int index = row * stride + col;
        float nearest = MaxSpacing * MaxSpacing;
        // Check our own bucket first. Most rejected points in dense scenes stop here.
        foreach (var offset in offsets)
        {
            for (int k = heads[index + offset]; k >= 0; k = next[k])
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
        next.Add(heads[index]);
        heads[index] = points.Count;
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
