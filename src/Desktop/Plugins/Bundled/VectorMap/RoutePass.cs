using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Silk.NET.OpenGLES;

namespace AtlasForge;

// Keep route endpoints near the origin for precision. One upload covers short pans.
internal sealed class RoutePass(RelationLayer relations) : IRenderPass
{
    readonly List<Vector4> segments = [];
    readonly List<Shape> uploaded = [];
    uint buffer;
    Rect coverage;
    Point origin;
    (long Membership, long Scene)? version;

    public void Draw(RenderFrame frame)
    {
        var map = frame.Map;
        var camera = map.Camera;
        if (camera.Overview)
            return;
        var gl = frame.Gl;
        var key = (relations.Revision, map.Revision);
        var view = camera.View.Inflate(4 / camera.Scale);
        var moved = !coverage.Contains(view);
        if (
            moved
            || version is not { } previous
            || previous.Membership != relations.Revision
            || map.ChangedSince(previous.Scene, coverage)
        )
        {
            if (moved)
                coverage = view.Inflate(VectorMetrics.ResidentPadding / camera.Scale);
            if (
                moved
                || !uploaded.SequenceEqual(relations.Routes(coverage), ReferenceEqualityComparer.Instance)
            )
            {
                origin = camera.Center;
                Rebuild(gl);
            }
        }
        version = key;
        if (segments.Count == 0)
            return;
        var program = frame.Programs["routes"];
        gl.UseProgram(program);
        var p = camera.Screen(origin);
        gl.Uniform4(
            gl.GetUniformLocation(program, "transform"),
            (float)p.X,
            (float)p.Y,
            (float)camera.Scale,
            (float)(camera.Size.Width / frame.Width)
        );
        gl.Uniform2(
            gl.GetUniformLocation(program, "clip"),
            2f / (float)camera.Size.Width,
            -2f / (float)camera.Size.Height
        );
        gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, (uint)segments.Count);
        map.Draws++;
    }

    void Rebuild(GL gl)
    {
        segments.Clear();
        uploaded.Clear();
        foreach (var shape in relations.Routes(coverage))
        {
            uploaded.Add(shape);
            var a = shape.Points[0] - origin;
            for (int i = 1; i < shape.Points.Length; i++)
            {
                var b = shape.Points[i] - origin;
                if (a != b)
                    segments.Add(new((float)a.X, (float)a.Y, (float)b.X, (float)b.Y));
                a = b;
            }
        }
        if (segments.Count > 0)
            Upload(gl);
    }

    unsafe void Upload(GL gl)
    {
        if (buffer == 0)
            buffer = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, buffer);
        fixed (Vector4* data = CollectionsMarshal.AsSpan(segments))
            gl.BufferData(
                BufferTargetARB.ArrayBuffer,
                (nuint)(segments.Count * sizeof(Vector4)),
                data,
                BufferUsageARB.DynamicDraw
            );
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribDivisor(0, 1);
        gl.VertexAttribPointer(0, 4, VertexAttribPointerType.Float, false, (uint)sizeof(Vector4), null);
    }

    public void Release(GL gl)
    {
        if (buffer != 0)
            gl.DeleteBuffer(buffer);
    }
}
