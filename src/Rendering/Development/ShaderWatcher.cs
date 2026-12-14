#if DEBUG
using System.Reflection;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

// File events can arrive in bursts, including a rename when an editor saves atomically.
// Keep file I/O off the graphics thread. Only publish a complete set of sources.
internal sealed class ShaderWatcher : IDisposable
{
    const int SettleMs = 100;
    readonly FileSystemWatcher files;
    readonly Timer timer;
    readonly string directory;
    readonly string[] inputs;
    readonly Action redraw;
    int generation;
    bool disposed;
    readonly object gate = new();
    Snapshot? pending;

    internal sealed record Snapshot(Dictionary<string, string> Sources, string? Error);

    public ShaderWatcher(string directory, bool gles, Action redraw)
    {
        this.directory = directory;
        this.redraw = redraw;
        inputs =
        [
            ShaderCompiler.Profile(gles),
            "fill.vert",
            "fill.frag",
            "line.vert",
            "line.frag",
            "imagery.vert",
            "imagery.frag",
        ];
        files = new FileSystemWatcher(directory);
        timer = new Timer(Read);
        files.Changed += Changed;
        files.Created += Changed;
        files.Deleted += Changed;
        files.Renamed += (_, e) =>
        {
            if (inputs.Contains(e.OldName) || inputs.Contains(e.Name))
                Schedule();
        };
        files.Error += (_, _) => Schedule();
        files.EnableRaisingEvents = true;
        // A source may have changed since the last build or during context loss.
        Schedule();
    }

    void Changed(object sender, FileSystemEventArgs e)
    {
        if (inputs.Contains(e.Name))
            Schedule();
    }

    void Schedule()
    {
        lock (gate)
        {
            if (disposed)
                return;
            generation++;
            timer.Change(SettleMs, Timeout.Infinite);
        }
    }

    void Read(object? state)
    {
        int revision;
        lock (gate)
        {
            if (disposed)
                return;
            revision = generation;
        }
        Snapshot result;
        try
        {
            var sources = inputs.ToDictionary(
                name => name,
                name => File.ReadAllText(Path.Combine(directory, name))
            );
            result = new(sources, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            result = new([], e.Message);
        }
        lock (gate)
        {
            if (disposed || revision != generation)
                return;
            Interlocked.Exchange(ref pending, result);
        }
        Dispatcher.UIThread.Post(() =>
        {
            lock (gate)
            {
                if (disposed)
                    return;
            }
            redraw();
        });
    }

    public Snapshot? Take() => Interlocked.Exchange(ref pending, null);

    public void Dispose()
    {
        lock (gate)
            disposed = true;
        timer.Dispose();
        files.Dispose();
    }
}

public sealed partial class MapRenderer
{
    ShaderWatcher? watcher;
    public event Action<string?>? ShaderReloaded;

    public string? ShaderDirectory { get; set; } =
        typeof(MapRenderer)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "ShaderDirectory")
            ?.Value;

    void StartShaderWatcher()
    {
        StopShaderWatcher();
        if (ShaderDirectory == null || !Directory.Exists(ShaderDirectory))
            return;
        try
        {
            watcher = new ShaderWatcher(ShaderDirectory, gles, RequestNextFrameRendering);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ReportShaders("Shader watcher unavailable: " + e.Message);
        }
    }

    void StopShaderWatcher()
    {
        watcher?.Dispose();
        watcher = null;
    }

    void ReportShaders(string? error)
    {
        Log?.Invoke(error == null ? "Shaders reloaded" : "Shader reload failed: " + error);
        Dispatcher.UIThread.Post(() => ShaderReloaded?.Invoke(error));
    }

    void ApplyPendingShaders()
    {
        if (watcher?.Take() is not { } update)
            return;
        if (update.Error != null)
        {
            ReportShaders(update.Error);
            return;
        }
        try
        {
            ReplacePrograms(new ShaderCompiler(gl, gles, name => update.Sources[name]));
            ReportShaders(null);
        }
        catch (InvalidOperationException e)
        {
            ReportShaders(e.Message);
        }
    }
}
#endif
