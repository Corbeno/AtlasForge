#if DEBUG
using System.Reflection;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

// File events can arrive in bursts, including a rename when an editor saves atomically.
// Keep file I/O off the graphics thread. Only publish a complete set of sources.
internal sealed class ShaderWatcher : IDisposable
{
    const int SettleMs = 100;
    readonly List<FileSystemWatcher> watchers = [];
    readonly Timer timer;
    readonly Dictionary<string, string> inputs;
    readonly Action redraw;
    int generation;
    bool disposed;
    readonly object gate = new();
    Snapshot? pending;

    internal sealed record Snapshot(Dictionary<string, string> Sources, string? Error);

    public ShaderWatcher(Dictionary<string, string> inputs, Action redraw)
    {
        this.inputs = inputs;
        this.redraw = redraw;
        timer = new Timer(Read);
        try
        {
            foreach (var folder in inputs.Values.Select(Path.GetDirectoryName).Distinct())
            {
                var files = new FileSystemWatcher(folder!);
                watchers.Add(files);
                files.Changed += Changed;
                files.Created += Changed;
                files.Deleted += Changed;
                files.Renamed += (_, e) =>
                {
                    if (inputs.ContainsValue(e.OldFullPath) || inputs.ContainsValue(e.FullPath))
                        Schedule();
                };
                files.Error += (_, _) => Schedule();
                files.EnableRaisingEvents = true;
            }
            Schedule();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void Changed(object sender, FileSystemEventArgs e)
    {
        if (inputs.ContainsValue(e.FullPath))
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
            var sources = inputs.ToDictionary(pair => pair.Key, pair => File.ReadAllText(pair.Value));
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
        foreach (var files in watchers)
            files.Dispose();
    }
}

public sealed partial class MapRenderer
{
    ShaderWatcher? watcher;

    /// <summary>Debug notification on the UI thread. Null means reload succeeded, otherwise the message explains the failure.</summary>
    public event Action<string?>? ShaderReloaded;

    /// <summary>Optional Debug directory overriding all shader paths, including the profile header.</summary>
    public string? ShaderDirectory { get; set; }
    static readonly string? Profiles = typeof(MapRenderer)
        .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "ShaderDirectory")
        ?.Value;

    /// <summary>Map watched shader filenames to disk paths. Pass true for OpenGL ES or false for desktop GL.</summary>
    public Dictionary<string, string> ShaderFiles(bool es)
    {
        var files = new Dictionary<string, string>();
        void Include(string name, string? folder)
        {
            if (folder != null && Directory.Exists(ShaderDirectory ?? folder))
                files[name] = Path.GetFullPath(Path.Combine(ShaderDirectory ?? folder, name));
        }
        Include(ShaderCompiler.Profile(es), Profiles);
        foreach (var id in Pipeline.Passes.Values.SelectMany(p => p.Shaders).Distinct())
        {
            if (!Pipeline.Shaders.TryGetValue(id, out var definitions))
                continue;
            var folder = definitions[^1].DebugDirectory;
            Include(id + ".vert", folder);
            Include(id + ".frag", folder);
        }
        return files;
    }

    void StartShaderWatcher()
    {
        StopShaderWatcher();
        try
        {
            var files = ShaderFiles(gles);
            if (files.Count > 0)
                watcher = new ShaderWatcher(files, RequestNextFrameRendering);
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
            ReplacePrograms(update.Sources);
            ReportShaders(null);
        }
        catch (InvalidOperationException e)
        {
            ReportShaders(e.Message);
        }
    }
}
#endif
