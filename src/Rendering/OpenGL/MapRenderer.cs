using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Silk.NET.OpenGLES;

namespace AtlasForge.Rendering;

/// <summary>The editor's OpenGL map surface. Register custom drawing with PluginBuilder.RenderPass.</summary>
public sealed partial class MapRenderer : OpenGlControlBase
{
    /// <summary>Camera shared with Editor.Camera.</summary>
    public readonly Camera Camera = new();

    /// <summary>Current meshes by map cell. Read them during drawing and let the renderer manage updates.</summary>
    public readonly Dictionary<Cell, Mesh> Scene = new();

    /// <summary>Scene version for detecting mesh changes. This is independent of Document.Revision.</summary>
    public long Revision { get; private set; }

    /// <summary>Host callback for rendering errors. Preserve the editor's handler.</summary>
    public Action<string>? Error;

    /// <summary>Host callback after a scene update. Preserve the editor's handler.</summary>
    public Action? Updated;

    /// <summary>Graphics device description, or null before initialization.</summary>
    public string? Device;

    /// <summary>Visible chunks reported by drawing passes in the current frame.</summary>
    public int Visible;

    /// <summary>Draw calls counted by the passes in the current frame.</summary>
    public int Draws;

    /// <summary>CPU time spent processing the frame in milliseconds. This excludes waiting for the GPU to finish.</summary>
    public double CpuMs;

    /// <summary>Stopwatch timestamp at the start of frame drawing.</summary>
    public long FrameStart;

    /// <summary>Number of map frames submitted since this control was created. Sample the difference over time to measure redraw rate without waiting for the GPU.</summary>
    public long FrameCount { get; private set; }

    /// <summary>Host diagnostic callback. Use PluginHost.Log from editor plugins.</summary>
    public Action<string>? Log;

    /// <summary>Frame diagnostics receive physical width, height, GL error and a pixel reader. Only read pixels during the callback.</summary>
    public Action<int, int, uint, Func<byte[]>>? FrameTest;

    /// <summary>Set up passes before the map is shown. Use PluginBuilder for plugin registrations.</summary>
    public RenderPipeline Pipeline { get; set; } = new();
    GL gl = null!;
    bool ready;
    bool gles;
    Dictionary<string, uint> programs = new();

    // An invalid inline override cannot change on disk. Keep its working fallback on reload.
    readonly Dictionary<string, ShaderSource> inlineFallbacks = new();
    readonly List<ActivePass> passes = new();

    sealed class ActivePass(RenderStep step)
    {
        public RenderStep Step => step;
        public IRenderPass? Pass;
        public uint Vao;
        public bool Failed;
    }

    void CreatePass(ActivePass p)
    {
        try
        {
            p.Pass = p.Step.Create() ?? throw new InvalidOperationException("Missing render pass instance");
            p.Vao = gl.GenVertexArray();
            p.Failed = false;
        }
        catch (Exception ex)
        {
            p.Failed = true;
            Report(p.Step.OnFailure ?? p.Step.Failed, ex);
        }
    }

    /// <summary>Create the drawing passes and programs for a new OpenGL context.</summary>
    protected override void OnOpenGlInit(GlInterface api)
    {
        try
        {
            gl = GL.GetApi(api.GetProcAddress);
            Device = gl.GetStringS(StringName.Renderer);
            var version = gl.GetStringS(StringName.Version);
            gles = version.Contains("OpenGL ES");
            Log?.Invoke($"{Device} / {version}");
            foreach (var step in Pipeline.Passes.Values.OrderBy(step => step.Order))
            {
                var p = new ActivePass(step);
                passes.Add(p);
                if (step.Paused?.Invoke() == true)
                    p.Failed = true;
                else
                    CreatePass(p);
            }
            ReplacePrograms();
#if DEBUG
            StartShaderWatcher();
#endif
            ready = true;
            Dispatcher.UIThread.Post(() => Updated?.Invoke());
        }
        catch (Exception e)
        {
            Failure(e);
        }
    }

    void Report(Action<Exception> failed, Exception ex)
    {
        failed(ex);
        Dispatcher.UIThread.Post(() => Error?.Invoke("GPU plugin error · " + ex.Message));
    }

    // Startup can fall back to a previous definition. Live edits must succeed as a set.
    void ReplacePrograms(Dictionary<string, string>? edits = null)
    {
        var next = new Dictionary<string, uint>();
        var profile = ShaderCompiler.Profile(gles);
        try
        {
            foreach (var id in passes.SelectMany(p => p.Step.Shaders).Distinct())
            {
                if (!Pipeline.Shaders.TryGetValue(id, out var definitions))
                {
                    foreach (var p in passes.Where(p => p.Step.Shaders.Contains(id)))
                        Report(p.Step.Failed, new InvalidOperationException($"Missing shader {id}"));
                    continue;
                }
                if (edits != null && inlineFallbacks.TryGetValue(id, out var fallback))
                    definitions = [fallback];
                for (int i = definitions.Count - 1; i >= 0; i--)
                {
                    var source = definitions[i];
                    string Read(string file) =>
                        edits?.GetValueOrDefault(file)
                        ?? (
                            file == profile ? ShaderCompiler.ReadEmbedded(file)
                            : file.EndsWith(".vert", StringComparison.Ordinal) ? source.Vertex
                            : source.Fragment
                        );
                    try
                    {
                        next[id] = new ShaderCompiler(gl, gles, Read).Link(id);
                        if (
                            edits == null
                            && i != definitions.Count - 1
                            && definitions[^1].DebugDirectory == null
                        )
                            inlineFallbacks[id] = source;
                        break;
                    }
                    catch (InvalidOperationException ex) when (edits == null)
                    {
                        Report(source.Failed, ex);
                    }
                }
            }
        }
        catch
        {
            foreach (var program in next.Values)
                gl.DeleteProgram(program);
            throw;
        }
        foreach (var program in programs.Values)
            gl.DeleteProgram(program);
        programs = next;
    }

    void Failure(Exception e)
    {
        ready = false;
        Log?.Invoke(e.ToString());
        Dispatcher.UIThread.Post(() => Error?.Invoke("GPU error · " + e.Message));
    }

    /// <summary>Release resources while the OpenGL context is still usable.</summary>
    protected override void OnOpenGlDeinit(GlInterface api) => Shutdown(false);

    /// <summary>Forget resources after the context disappears.</summary>
    protected override void OnOpenGlLost() => Shutdown(true);

    void Shutdown(bool lost)
    {
#if DEBUG
        StopShaderWatcher();
#endif
        ready = false;
        foreach (var p in passes)
            ReleasePass(p, lost);
        passes.Clear();
        if (!lost)
            foreach (var program in programs.Values)
                gl.DeleteProgram(program);
        programs.Clear();
        inlineFallbacks.Clear();
        gl?.Dispose();
    }

    /// <summary>Draw the active passes into the map framebuffer.</summary>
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

    void BindTarget(int fb, int w, int h, uint vao)
    {
        gl.BindVertexArray(vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
        gl.UseProgram(0);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, 0);
        gl.ColorMask(true, true, true, true);
        gl.BlendEquation(BlendEquationModeEXT.FuncAdd);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
        gl.Viewport(0, 0, (uint)w, (uint)h);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        gl.Disable(EnableCap.ScissorTest);
        gl.Disable(EnableCap.StencilTest);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
    }

    void RenderMap(int fb)
    {
        var start = FrameStart = Stopwatch.GetTimestamp();
        var dpi = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int w = (int)Math.Round(Bounds.Width * dpi);
        int h = (int)Math.Round(Bounds.Height * dpi);
        BindTarget(fb, w, h, 0);
        gl.ClearColor(MapColors.BackgroundRed, MapColors.BackgroundGreen, MapColors.BackgroundBlue, 1);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        Visible = Draws = 0;
        var frame = new RenderFrame(gl, this, (uint)fb, w, h, gles, programs);
        foreach (var p in passes)
        {
            if (p.Failed && p.Step.Paused?.Invoke() == false)
            {
                ReleasePass(p, false);
                CreatePass(p);
            }
            if (p.Failed || p.Pass == null || !p.Step.Shaders.All(programs.ContainsKey))
                continue;
            BindTarget(fb, w, h, p.Vao);
            try
            {
                p.Pass.Draw(frame);
            }
            catch (Exception ex)
            {
                p.Failed = true;
                Report(p.Step.OnFailure ?? p.Step.Failed, ex);
            }
        }
        BindTarget(fb, w, h, 0);
        CpuMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        FrameCount++;
        if (FrameTest is { } inspect)
        {
            gl.Finish();
            inspect(w, h, (uint)gl.GetError(), () => Capture(w, h));
        }
    }

    void ReleasePass(ActivePass p, bool lost)
    {
        try
        {
            if (lost)
                p.Pass?.ContextLost();
            else
                p.Pass?.Release(gl);
        }
        catch (Exception ex)
        {
            Report(p.Step.Failed, ex);
        }
        if (!lost && p.Vao != 0)
            gl.DeleteVertexArray(p.Vao);
        p.Vao = 0;
        p.Pass = null;
    }

    unsafe byte[] Capture(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        fixed (byte* ptr = pixels)
            gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        return pixels;
    }
}
