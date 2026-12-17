using Avalonia.OpenGL.Controls;

namespace AtlasForge.Rendering;

public sealed partial class MapRenderer
{
    /// <summary>Invoked concurrently on worker threads for dirty map cells.</summary>
    public Func<Cell, Shape[], Mesh> BuildMesh { get; set; } = Mesh.Build;

    public void Clear()
    {
        Scene.Clear();
        ticket.Clear();
        Revision++;
        RequestNextFrameRendering();
    }

    public async void Rebuild(SpatialIndex index)
    {
        if (index.Dirty.Count == 0)
            return;
        var id = ++serial;
        var jobs = new List<(Cell Cell, Shape[] Data)>();
        foreach (var c in index.Dirty)
        {
            if (index.Buckets.TryGetValue(c, out var bucket))
            {
                ticket[c] = id;
                jobs.Add((c, bucket.Values.ToArray()));
            }
            else
            {
                Scene.Remove(c);
                ticket.Remove(c);
            }
        }
        index.Dirty.Clear();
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
            Status?.Invoke(e.GetBaseException().Message);
        }
    }
}
