namespace AtlasForge;

public sealed partial class PluginBuilder
{
    internal readonly record struct Observer(Action<Cell, Mesh> Run);

    internal readonly record struct Builder(Func<Editor, Func<Cell, Shape[], Mesh>> Capture);

    internal readonly Dictionary<string, Builder?> Builders = [];
    internal readonly Dictionary<string, Observer?> Observers = [];

    /// <summary>Build immutable geometry on workers and synchronously for previews. Keep this thread safe.</summary>
    public void MeshBuilder(string id, Func<Cell, Shape[], Mesh> build) => MeshBuilder(id, _ => build);

    /// <summary>Capture dependencies before Ready and on builder retry. Later builders take precedence.</summary>
    public void MeshBuilder(string id, Func<Editor, Func<Cell, Shape[], Mesh>> capture) =>
        Builders[id] = new Builder(capture);

    /// <summary>Suppress a previously registered builder by ID, including its fallback.</summary>
    public void RemoveMeshBuilder(string id) => Builders[id] = null;

    /// <summary>Inspect completed meshes on workers, for example to prepare labels. Do not mutate the mesh.</summary>
    public void MeshObserver(string id, Action<Cell, Mesh> observe) => Observers[id] = new Observer(observe);

    /// <summary>Suppress an earlier mesh observer by ID.</summary>
    public void RemoveMeshObserver(string id) => Observers[id] = null;
}

internal sealed partial class PluginRegistry
{
    internal Func<Cell, Shape[], Mesh> ResolveMeshBuilder(Editor editor, Func<Cell, Shape[], Mesh> fallback)
    {
        var builders = new List<(PluginEntry Owner, string Key, Func<Cell, Shape[], Mesh> Build)>();
        var seen = new HashSet<string>();
        foreach (var plugin in active.AsEnumerable().Reverse())
        foreach (var (id, item) in plugin.Plugin.Builders.Reverse())
        {
            if (!seen.Add(id) || item is not { } builder)
                continue;
            var key = "builder/" + id;
            plugin.Owner.Attempt(key, () => builders.Add((plugin.Owner, key, builder.Capture(editor))));
        }
        return (cell, shapes) =>
        {
            for (int i = 0; i < builders.Count; i++)
            {
                var (owner, key, build) = builders[i];
                if (owner.Suspended(key))
                {
                    if (i == builders.Count - 1)
                        return MapRenderer.Unavailable;
                    continue;
                }
                try
                {
                    return build(cell, shapes) ?? throw new InvalidOperationException("Missing cell mesh.");
                }
                catch (Exception error)
                {
                    owner.Fault(key, error);
                    if (i == builders.Count - 1)
                        throw;
                }
            }
            return fallback(cell, shapes);
        };
    }

    internal Action<Cell, Mesh, CancellationToken> ResolveMeshObservers()
    {
        var observers = Resolve(p => p.Observers)
            .Select(x => (x.Owner, Key: "observer/" + x.Id, x.Item.Run))
            .ToArray();
        return (cell, mesh, token) =>
        {
            foreach (var (owner, key, run) in observers)
            {
                if (token.IsCancellationRequested)
                    return;
                owner.Attempt(key, static args => args.run(args.cell, args.mesh), (run, cell, mesh));
            }
        };
    }
}
