using Avalonia.OpenGL.Controls;

namespace AtlasForge.Rendering;

public sealed partial class MapRenderer
{
    /// <summary>Set during Starting to build a mesh from a cell and its shapes. Calls run concurrently on workers. Avoid UI access and use Mesh.Build with a style callback for standard geometry.</summary>
    public Func<Cell, Shape[], Mesh> BuildMesh { get; set; } =
        (cell, _) =>
            new(
                new Avalonia.Rect(cell.Origin, new Avalonia.Size(Cell.Span, Cell.Span)),
                [],
                [],
                new int[Mesh.Layers + 1],
                []
            );

    /// <summary>Remove the current meshes, discard pending rebuilds and request a frame. The document stays intact.</summary>
    public void Clear()
    {
        Scene.Clear();
        ticket.Clear();
        Revision++;
        RequestNextFrameRendering();
    }

    /// <summary>Schedule a rebuild of changed cells. Call on the UI thread. This consumes the index's dirty set and returns before drawing finishes.</summary>
    /// <param name="index">Spatial index of the displayed document. Call InvalidateAll first if a new style affects the whole map.</param>
    public async void Rebuild(SpatialIndex index)
    {
        var cells = index.TakeDirty();
        if (cells.Length == 0)
            return;
        var id = ++serial;
        var jobs = new List<(Cell Cell, Shape[] Data)>();
        foreach (var c in cells)
        {
            var bucket = index.CellShapes(c);
            if (bucket.Length != 0)
            {
                ticket[c] = id;
                jobs.Add((c, bucket));
            }
            else
            {
                Scene.Remove(c);
                ticket.Remove(c);
            }
        }

        try
        {
            var build = BuildMesh;
            var meshes = new Mesh[jobs.Count];
            await Task.Run(() =>
                Parallel.For(
                    0,
                    jobs.Count,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2),
                    },
                    i => meshes[i] = build(jobs[i].Cell, jobs[i].Data)
                )
            );
            for (int i = 0; i < jobs.Count; i++)
            {
                var c = jobs[i].Cell;
                if (ticket.GetValueOrDefault(c) != id)
                    continue;
                Scene[c] = meshes[i];
                ticket.Remove(c);
            }
            Revision++;
            RequestNextFrameRendering();
            Updated?.Invoke();
        }
        catch (Exception e)
        {
            Error?.Invoke(e.GetBaseException().Message);
        }
    }
}
