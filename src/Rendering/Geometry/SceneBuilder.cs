using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Threading;

namespace AtlasForge.Rendering;

public sealed partial class MapRenderer
{
    internal static Mesh EmptyMesh(Cell cell, Shape[] _) =>
        new(new Rect(cell.Origin, new Size(Cell.Span, Cell.Span)), [], [], new int[Mesh.Layers + 1], []);

    // A suspended builder cannot replace a previously published cell.
    internal static readonly Mesh Unavailable = EmptyMesh(default, []);

    /// <summary>Build geometry without publishing it. Preview calls run synchronously, cell builds run on workers.</summary>
    public Func<Cell, Shape[], Mesh> BuildMesh { get; internal set; } = EmptyMesh;

    MeshQueue? queue;
    internal bool DeferRebuild { get; set; }
    internal Action<Cell, Mesh, CancellationToken>? ObserveMesh { get; set; }
    readonly SceneChanges changes = new();

    /// <summary>True if any mesh in this region changed since the supplied scene revision, including removals.</summary>
    public bool ChangedSince(long revision, Rect region) => changes.Intersects(revision, region);

    internal Task StopWorkers()
    {
        DeferRebuild = true;
        Clear();
        return queue?.Drain() ?? Task.CompletedTask;
    }

    /// <summary>Remove the current meshes, discard pending rebuilds and request a frame. The document stays intact.</summary>
    public void Clear()
    {
        Scene.Clear();
        queue?.Clear();
        Revision++;
        changes.Reset(Revision);
        RequestNextFrameRendering();
    }

    /// <summary>Schedule changed cells on the UI thread. Finished cells are published incrementally.</summary>
    /// <param name="index">Spatial index of the displayed document. Call InvalidateAll first if a new style affects the whole map.</param>
    public void Rebuild(SpatialIndex index)
    {
        if (DeferRebuild)
            return;
        var cells = index.TakeDirty();
        if (cells.Length == 0)
            return;
        queue ??= new MeshQueue(
            Math.Max(1, Environment.ProcessorCount - 2),
            action => Dispatcher.UIThread.Post(action, DispatcherPriority.Background),
            Scene,
            message => Error?.Invoke(message),
            () =>
            {
                Revision++;
                RequestNextFrameRendering();
                Updated?.Invoke();
            },
            ObserveMesh,
            bounds => changes.Add(Revision + 1, bounds)
        );
        queue.Schedule(cells, index, Camera.View, BuildMesh);
    }
}

// Only the completion queue crosses threads. Take immutable snapshots just before
// dispatch, so a large file or a burst of edits cannot queue a second copy of the map.
internal sealed class MeshQueue(
    int capacity,
    Action<Action> post,
    Dictionary<Cell, Mesh> scene,
    Action<string> report,
    Action publish,
    Action<Cell, Mesh, CancellationToken>? observe = null,
    Action<Rect>? invalidate = null
)
{
    sealed class Job(Cell cell, SpatialIndex index, Func<Cell, Shape[], Mesh> build)
    {
        public readonly Cell Cell = cell;
        public readonly SpatialIndex Index = index;
        public readonly Func<Cell, Shape[], Mesh> Build = build;
        public readonly CancellationTokenSource Cancellation = new();
        public bool Cancelled => Cancellation.IsCancellationRequested;
    }

    readonly LinkedList<Job> pending = new();
    readonly Dictionary<Cell, LinkedListNode<Job>> latest = [];
    readonly Dictionary<Cell, Task> running = [];

    internal Task Drain() => Task.WhenAll(running.Values);

    readonly ConcurrentQueue<(Job Job, Mesh? Mesh, Exception? Error)> completed = new();
    int posted;

    internal void Clear()
    {
        foreach (var node in latest.Values)
            node.Value.Cancellation.Cancel();
        pending.Clear();
        latest.Clear();
    }

    internal void Schedule(Cell[] cells, SpatialIndex index, Rect view, Func<Cell, Shape[], Mesh> build)
    {
        bool changed = false;
        foreach (var cell in cells)
        {
            if (latest.Remove(cell, out var prior))
            {
                prior.Value.Cancellation.Cancel();
                if (prior.List != null)
                    pending.Remove(prior);
            }
            if (!index.HasVisibleShapes(cell))
            {
                changed |= Remove(cell);
                continue;
            }
            var job = new Job(cell, index, build);
            // At most one worker per cell. Keep replacing the waiting job until
            // the previous worker releases its slot, even if other slots are free.
            if (running.ContainsKey(cell))
            {
                latest[cell] = new(job);
                continue;
            }
            var visible = new Rect(cell.Origin, new Size(Cell.Span, Cell.Span)).Intersects(view);
            latest[cell] = visible ? pending.AddFirst(job) : pending.AddLast(job);
        }
        Pump(changed);
    }

    bool Remove(Cell cell)
    {
        if (!scene.Remove(cell, out var previous))
            return false;
        invalidate?.Invoke(previous.Bounds);
        return true;
    }

    void Pump(bool changed = false)
    {
        while (completed.TryDequeue(out var result))
        {
            var (job, mesh, error) = result;
            running.Remove(job.Cell);
            if (job.Cancelled)
            {
                if (latest.TryGetValue(job.Cell, out var replacement))
                    pending.AddFirst(replacement);
                continue;
            }
            latest.Remove(job.Cell);
            if (error != null)
                report($"Mesh {job.Cell} · {error.Message}");
            else if (mesh != null)
            {
                if (scene.TryGetValue(job.Cell, out var previous) && previous.Bounds != mesh.Bounds)
                    invalidate?.Invoke(previous.Bounds);
                invalidate?.Invoke(mesh.Bounds);
                scene[job.Cell] = mesh;
                changed = true;
            }
        }
        while (running.Count < capacity && pending.First is { Value: var job })
        {
            pending.RemoveFirst();
            var snapshot = job.Index.CellShapes(job.Cell);
            if (snapshot.Length == 0)
            {
                latest.Remove(job.Cell);
                changed |= Remove(job.Cell);
                continue;
            }
            running.Add(job.Cell, Task.Run(() => Run(job, snapshot)));
        }
        if (changed)
            publish();
    }

    void Run(Job job, Shape[] snapshot)
    {
        try
        {
            var mesh = job.Cancelled ? null : job.Build(job.Cell, snapshot);
            if (ReferenceEquals(mesh, MapRenderer.Unavailable))
                mesh = null;
            if (mesh != null && !job.Cancelled)
                observe?.Invoke(job.Cell, mesh, job.Cancellation.Token);
            completed.Enqueue((job, mesh, null));
        }
        catch (Exception ex)
        {
            completed.Enqueue((job, null, ex));
        }
        if (Interlocked.Exchange(ref posted, 1) == 0)
            post(() =>
            {
                Volatile.Write(ref posted, 0);
                Pump();
            });
    }
}
