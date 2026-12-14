using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Silk.NET.OpenGLES;

namespace AtlasForge.Rendering;

public sealed partial class MapRenderer : OpenGlControlBase
{
    public readonly Camera Camera = new();
    public readonly Dictionary<Cell, Mesh> Scene = new();
    public long Revision { get; private set; }
    public Action<string>? Status;
    public Action? Updated;
    public bool Nodes = true;
    public string? Device;
    public int Visible;
    public int Draws;
    public double CpuMs;
    public long FrameStart;
    public Action<string>? Log;
    public Action<int, int, uint, Func<byte[]>>? FrameTest;
    readonly Dictionary<Cell, GpuChunk> resident = new();
    readonly Dictionary<Cell, long> ticket = new();
    readonly List<(Cell Cell, GpuChunk Gpu)> draw = new();
    long serial;
    GL gl = null!;
    uint fillProgram;
    uint lineProgram;
    uint vao;
    bool ready;
    bool gles;

    record GpuChunk(Mesh Source, uint Areas, uint Strokes);

    protected override void OnOpenGlInit(GlInterface api)
    {
        try
        {
            gl = GL.GetApi(api.GetProcAddress);
            Device = gl.GetStringS(StringName.Renderer);
            var version = gl.GetStringS(StringName.Version);
            gles = version.Contains("OpenGL ES");
            Log?.Invoke($"{Device} / {version}");
            vao = gl.GenVertexArray();
#if DEBUG
            StartShaderWatcher();
            try
            {
                ReplacePrograms(new ShaderCompiler(gl, gles));
            }
            catch (Exception e) when (watcher != null)
            {
                // A Debug build can start with a broken embedded shader. Let the next save repair it.
                ReportShaders(e.Message);
            }
#else
            ReplacePrograms(new ShaderCompiler(gl, gles));
#endif
            Dispatcher.UIThread.Post(() => Updated?.Invoke());
        }
        catch (Exception e)
        {
            Failure(e);
        }
    }

    // Replace all passes together, so a failed link never leaves a half-updated frame.
    void ReplacePrograms(ShaderCompiler compiler)
    {
        uint fill = compiler.Link("fill");
        uint line = 0;
        uint imagery;
        try
        {
            line = compiler.Link("line");
            imagery = compiler.Link("imagery");
        }
        catch
        {
            gl.DeleteProgram(fill);
            if (line != 0)
                gl.DeleteProgram(line);
            throw;
        }
        if (fillProgram != 0)
            gl.DeleteProgram(fillProgram);
        if (lineProgram != 0)
            gl.DeleteProgram(lineProgram);
        if (imageryProgram != 0)
            gl.DeleteProgram(imageryProgram);
        imageryProgram = imagery;
        fillProgram = fill;
        lineProgram = line;
        ready = true;
    }

    void Failure(Exception e)
    {
        ready = false;
        Log?.Invoke(e.ToString());
        Dispatcher.UIThread.Post(() => Status?.Invoke("GPU error · " + e.Message));
    }

    void Free(GpuChunk g)
    {
        gl.DeleteBuffer(g.Areas);
        gl.DeleteBuffer(g.Strokes);
    }

    protected override void OnOpenGlDeinit(GlInterface api)
    {
#if DEBUG
        StopShaderWatcher();
#endif
        if (gl == null)
            return;
        foreach (var g in resident.Values)
            Free(g);
        resident.Clear();
        foreach (var entry in textures.Values)
            gl.DeleteTexture(entry.Texture);
        gl.DeleteProgram(imageryProgram);
        gl.DeleteVertexArray(vao);
        gl.DeleteProgram(lineProgram);
        gl.DeleteProgram(fillProgram);
        textures.Clear();
        imageryProgram = fillProgram = lineProgram = vao = 0;
        gl.Dispose();
        ready = false;
    }

    protected override void OnOpenGlLost()
    {
#if DEBUG
        StopShaderWatcher();
#endif
        textures.Clear();
        imageryProgram = fillProgram = lineProgram = vao = 0;
        resident.Clear();
        ready = false;
    }

    unsafe uint Upload<T>(T[] data)
        where T : unmanaged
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

    protected override void OnOpenGlRender(GlInterface api, int fb)
    {
#if DEBUG
        ApplyPendingShaders();
#endif
        if (!ready || Camera.Size.Width < 1 || Camera.Size.Height < 1)
            return;
        try
        {
            RenderMap(fb);
        }
        catch (Exception e)
        {
            Failure(e);
        }
    }

    void PrepareVisibleChunks()
    {
        var view = Camera.View.Inflate(RenderMetrics.CullPadding / Camera.Scale);
        var keep = view.Inflate(RenderMetrics.ResidentPadding / Camera.Scale);
        draw.Clear();
        Draws = 0;
        foreach (var (c, g) in resident)
            if (!g.Source.Bounds.Intersects(keep) || Scene.GetValueOrDefault(c) != g.Source)
            {
                Free(g);
                resident.Remove(c);
            }
        foreach (var (c, m) in Scene)
        {
            if (!m.Bounds.Intersects(view))
                continue;
            if (!resident.TryGetValue(c, out var gpu))
                resident[c] = gpu = new(m, Upload(m.Fills), Upload(m.Lines));
            draw.Add((c, gpu));
        }
        draw.Sort((a, b) => b.Gpu.Source.Bounds.Width.CompareTo(a.Gpu.Source.Bounds.Width));
        Visible = draw.Count;
    }

    void RenderMap(int fb)
    {
        var start = FrameStart = Stopwatch.GetTimestamp();
        var dpi = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int w = (int)Math.Round(Bounds.Width * dpi);
        int h = (int)Math.Round(Bounds.Height * dpi);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
        gl.Viewport(0, 0, (uint)w, (uint)h);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        gl.Disable(EnableCap.ScissorTest);
        gl.Disable(EnableCap.StencilTest);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.ClearColor(MapColors.BackgroundRed, MapColors.BackgroundGreen, MapColors.BackgroundBlue, 1);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        if (Camera.Overview)
        {
            Draws = 0;
            Visible = 0;
            return;
        }
        PrepareVisibleChunks();
        gl.BindVertexArray(vao);
        if (Imagery is { Active: true } layer)
            DrawImagery(layer);
        DrawFills();
        DrawStrokes();
        gl.BindVertexArray(0);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
        gl.UseProgram(0);
        CpuMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (FrameTest is { } inspect)
        {
            gl.Finish();
            inspect(w, h, (uint)gl.GetError(), () => Capture(w, h));
        }
    }

    unsafe byte[] Capture(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        fixed (byte* ptr = pixels)
            gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        return pixels;
    }
}
