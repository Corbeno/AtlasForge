using System.Threading.Channels;

namespace AtlasForge.Tests;

public sealed class MeshQueueTests
{
    readonly Dictionary<Cell, Mesh> scene = [];
    readonly Channel<Action> callbacks = Channel.CreateUnbounded<Action>();
    readonly List<string> errors = [];
    int published;

    MeshQueue Create(int workers) =>
        new(workers, callback => callbacks.Writer.TryWrite(callback), scene, errors.Add, () => published++);

    async Task Dispatch()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var callback = await callbacks.Reader.ReadAsync(timeout.Token);
        callback();
    }

    static Mesh Build(Cell cell, Shape[] shapes) => Mesh.Build(cell, shapes, _ => default);

    static SpatialIndex Index()
    {
        var document = new Document();
        document.Merge([
            document.Node(new(1, 1)),
            document.Node(new(1 + Cell.Span, 1)),
            document.Node(new(1 + 2 * Cell.Span, 1)),
        ]);
        return document.Index;
    }

    [Fact]
    public async Task VisibleCellsPublishFirstAndOneFailureKeepsItsPreviousMesh()
    {
        var queue = Create(1);
        var index = Index();
        var cells = index.TakeDirty().OrderBy(cell => cell.X).ToArray();
        var failed = cells[0];
        var original = scene[failed] = Build(failed, index.CellShapes(failed));
        var view = new Rect(cells[2].Origin, new Size(15, 15));
        queue.Schedule(cells, index, view, (cell, shapes) =>
            cell == failed ? throw new InvalidOperationException("bad cell") : Build(cell, shapes)
        );
        await Dispatch();
        Assert.True(scene.ContainsKey(cells[2]));
        Assert.False(scene.ContainsKey(cells[1]));
        Assert.Equal(1, published);
        await Dispatch();
        Assert.Contains("bad cell", Assert.Single(errors));
        Assert.Same(original, scene[failed]);
        await Dispatch();
        Assert.True(scene.ContainsKey(cells[1]));
        Assert.Equal(2, published);
        queue.Schedule([failed], index, view, Build);
        await Dispatch();
        Assert.NotSame(original, scene[failed]);
        using var hidden = index.HideShapes([index.CellShapes(failed).Single().Data.Key]);
        queue.Schedule([failed], index, view, Build);
        Assert.False(scene.ContainsKey(failed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewWorkSupersedesInFlightAndCoalescesPendingCells(bool replaceDocument)
    {
        var queue = Create(3);
        var index = Index();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        queue.Schedule([default], index, default, (cell, shapes) =>
        {
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException();
            return Build(cell, shapes);
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (replaceDocument)
        {
            queue.Clear();
            index = Index();
        }
        queue.Schedule([default], index, default, (_, _) =>
            throw new InvalidOperationException("superseded")
        );
        var latest = Build(default, index.CellShapes(default));
        queue.Schedule([default], index, default, (_, _) => latest);
        release.Set();
        await Dispatch();
        Assert.Empty(scene);
        await Dispatch();
        Assert.Same(latest, scene[default]);
        Assert.Equal(1, published);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task BusyWorkerCannotDelayHidingOrCallObserversAfterClear()
    {
        int observed = 0;
        var queue = new MeshQueue(
            1,
            callback => callbacks.Writer.TryWrite(callback),
            scene,
            errors.Add,
            () => published++,
            (_, _, _) => observed++
        );
        var index = Index();
        var other = new Cell(1, 0);
        scene[other] = Build(other, index.CellShapes(other));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        queue.Schedule([default], index, default, (cell, shapes) =>
        {
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException();
            return Build(cell, shapes);
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var hidden = index.HideShapes([index.CellShapes(other).Single().Data.Key]);
        queue.Schedule([other], index, default, Build);
        Assert.Empty(scene);
        Assert.Equal(1, published);
        queue.Clear();
        var drain = queue.Drain();
        Assert.False(drain.IsCompleted);
        release.Set();
        await drain.WaitAsync(TimeSpan.FromSeconds(10));
        await Dispatch();
        Assert.Equal(0, observed);
        Assert.Empty(scene);
    }

    [Fact]
    public void RegionalInvalidationIncludesOldBoundsAndFallsBackAfterOverflowOrReset()
    {
        var changes = new SceneChanges();
        var view = new Rect(0, 0, 50, 50);
        var far = new Rect(500, 500, 20, 20);
        changes.Add(1, far);
        Assert.False(changes.Intersects(0, view));
        changes.Add(2, new Rect(10, 10, 0, 0));
        changes.Add(2, far);
        Assert.True(changes.Intersects(1, view));
        Assert.False(changes.Intersects(2, view));
        for (int i = 3; i <= 600; i++)
            changes.Add(i, far);
        Assert.True(changes.Intersects(2, view));
        Assert.False(changes.Intersects(500, view));
        changes.Reset(601);
        Assert.True(changes.Intersects(600, view));
    }

    [Fact]
    public async Task ClearDropsPendingCellsAndLateFaultsWithoutPublishing()
    {
        var queue = Create(2);
        var index = Index();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        queue.Schedule([default], index, default, (_, _) =>
        {
            started.SetResult();
            release.Wait(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("previous scene");
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        // A different cell can publish while the first builder is blocked.
        var other = new Cell(1, 0);
        queue.Schedule([other], index, default, Build);
        await Dispatch();
        Assert.True(scene.ContainsKey(other));
        queue.Schedule([default], index, default, Build);
        queue.Clear();
        release.Set();
        await Dispatch();
        Assert.Equal(1, published);
        Assert.Empty(errors);
        Assert.False(scene.ContainsKey(default));
    }
}
