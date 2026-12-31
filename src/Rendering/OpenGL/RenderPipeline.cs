using Silk.NET.OpenGLES;

namespace AtlasForge.Rendering;

/// <summary>One drawing step. Create a new instance for each graphics context.</summary>
public interface IRenderPass
{
    /// <summary>Draw into the current map target. Only use the frame during this call.</summary>
    /// <param name="frame">Host-owned state for this call. Read current program handles here and restore any extra GL state you change.</param>
    void Draw(RenderFrame frame);

    /// <summary>Delete your textures, buffers and other objects while the context is current.</summary>
    /// <param name="gl">Current OpenGL API. Delete your own resources and leave the host API and shader programs intact.</param>
    void Release(GL gl) { }

    /// <summary>The context disappeared. Drop any external references without calling OpenGL.</summary>
    void ContextLost() { }
}

/// <summary>State supplied by AtlasForge for one frame.</summary>
/// <param name="Gl">Borrowed OpenGL API. Never dispose it.</param>
/// <param name="Map">Current camera, scene meshes, layers and frame counters.</param>
/// <param name="Framebuffer">Map target to restore after drawing offscreen.</param>
/// <param name="Width">Target width in physical pixels.</param>
/// <param name="Height">Target height in physical pixels.</param>
/// <param name="IsGles">True for OpenGL ES, false for desktop OpenGL.</param>
/// <param name="Programs">Linked programs by shader ID. Look up handles each frame because reload can replace them.</param>
public readonly record struct RenderFrame(
    GL Gl,
    MapRenderer Map,
    uint Framebuffer,
    int Width,
    int Height,
    bool IsGles,
    IReadOnlyDictionary<string, uint> Programs
);

/// <summary>GLSL source without a version header. Debug builds can watch matching files on disk.</summary>
/// <param name="Vertex">Source that calculates each vertex position.</param>
/// <param name="Fragment">Source that colors each pixel.</param>
/// <param name="DebugDirectory">Folder to watch for edits, or null for inline code.</param>
/// <param name="Failed">Reports startup compile or link errors to the plugin that supplied this source.</param>
public sealed record ShaderSource(
    string Vertex,
    string Fragment,
    string? DebugDirectory,
    Action<Exception> Failed
);

/// <summary>Pass factory, draw order, required shader IDs and error handler for one plugin.</summary>
/// <param name="Order">Lower values draw earlier.</param>
/// <param name="Create">Creates the pass when a new graphics context is ready.</param>
/// <param name="Shaders">IDs of programs that must link before this pass can draw.</param>
/// <param name="Failed">Reports errors to the plugin that registered the step.</param>
public sealed record RenderStep(
    int Order,
    Func<IRenderPass> Create,
    string[] Shaders,
    Action<Exception> Failed
)
{
    internal Action<Exception>? OnFailure { get; init; }
    internal Func<bool>? Paused { get; init; }
}

/// <summary>Contributions collected before the map acquires its first graphics context.</summary>
public sealed class RenderPipeline
{
    /// <summary>For each shader ID, startup tries the newest definition first and falls back if it fails.</summary>
    public Dictionary<string, List<ShaderSource>> Shaders { get; } = new();

    /// <summary>Active drawing steps keyed by their unique public IDs.</summary>
    public Dictionary<string, RenderStep> Passes { get; } = new();
}
