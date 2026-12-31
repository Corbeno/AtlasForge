using System.Reflection;
using System.Runtime.Loader;

namespace AtlasForge;

// Resolve host types and declared providers by identity. Keep packaged libraries private.
internal sealed class PluginContext(PluginEntry entry, IEnumerable<PluginEntry> entries)
    : AssemblyLoadContext(entry.Id)
{
    readonly HashSet<string> pluginNames = entries
        .Where(e => e.Enabled)
        .Select(e => e.AssemblyName)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    protected override nint LoadUnmanagedDll(string name) =>
        entry.Package?.Native(name) is string path ? LoadUnmanagedDllFromPath(path) : 0;

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is null or "AtlasForge.PluginApi" or "AtlasForge.Core" or "AtlasForge.Rendering")
            return null;
        if (!pluginNames.Contains(name.Name))
        {
            if (
                name.Name.StartsWith("Avalonia", StringComparison.Ordinal)
                || name.Name.StartsWith("Silk.NET.", StringComparison.Ordinal)
                || name.Name.StartsWith("System.", StringComparison.Ordinal)
            )
                return null;
            using var library = entry.Package?.Open("lib/" + name.Name + ".dll");
            return library == null ? null : LoadFromStream(library);
        }
        foreach (var provider in entry.Providers.Values)
            if (
                provider.Active && provider.AssemblyName.Equals(name.Name, StringComparison.OrdinalIgnoreCase)
            )
                return provider.Assembly;
        throw new FileLoadException($"No active, declared dependency for {name.Name} in {entry.Id}.");
    }
}

internal sealed class PluginPlan
{
    readonly Dictionary<string, PluginEntry> installed;
    public List<PluginEntry> Order { get; } = [];
    public Dictionary<PluginEntry, string> Errors { get; } = new();

    public static PluginEntry? Resolve(
        IEnumerable<PluginEntry> entries,
        Dependency dep,
        bool allowDisabled = false
    )
    {
        if (!dep.Capability)
            return entries.FirstOrDefault(e => e.Id == dep.Id);
        var candidates = entries.Where(e =>
            e.Manifest.Capabilities.TryGetValue(dep.Id, out var v) && dep.Matches(v) && e.Manifest.Compatible
        );
        // Retain a disabled preference for a later re-enable. Never let it
        // suppress a compatible provider that is enabled for this launch.
        PluginEntry? automatic = null;
        PluginEntry? disabled = null;
        foreach (var candidate in candidates)
        {
            if (!candidate.Enabled)
            {
                if (disabled == null || candidate.Preferred.Contains(dep.Id))
                    disabled = candidate;
                continue;
            }
            if (candidate.Preferred.Contains(dep.Id))
                return candidate;
            automatic ??= candidate;
        }
        return automatic ?? (allowDisabled ? disabled : null);
    }

    internal IEnumerable<PluginEntry> Choices(string capability)
    {
        var requests = installed
            .Values.Where(e => e.Enabled)
            .SelectMany(e => e.Manifest.Dependencies)
            .Where(d => d.Capability && d.Id == capability)
            .ToArray();
        return installed.Values.Where(e =>
            e.Enabled
            && !Errors.ContainsKey(e)
            && e.Manifest.Capabilities.TryGetValue(capability, out var version)
            && (requests.Length == 0 || requests.Any(d => d.Matches(version)))
        );
    }

    public PluginEntry? Provider(Dependency dep)
    {
        var entry = Resolve(installed.Values, dep);
        if (dep.Capability && entry != null && Errors.ContainsKey(entry))
            entry = Resolve(installed.Values.Where(candidate => !Errors.ContainsKey(candidate)), dep)
                ?? entry;
        return entry is { Enabled: true } && (dep.Capability || dep.Matches(entry.Manifest.Version))
            ? entry
            : null;
    }

    public PluginPlan(IEnumerable<PluginEntry> entries)
    {
        installed = entries.ToDictionary(e => e.Id);
        var pending = installed.Values.Where(e => e.Enabled).ToList();
        var predecessors = pending.ToDictionary(e => e, e => new HashSet<PluginEntry>());
        foreach (var entry in pending)
        {
            if (!entry.Manifest.Compatible)
                Errors[entry] = $"Requires SDK {entry.Manifest.Api} · installed {PluginHost.ApiVersion}";
            foreach (var dep in entry.Manifest.Dependencies.Where(d => !d.Optional))
            {
                var provider = Resolve(installed.Values, dep, true);
                var error =
                    provider == null
                        ? dep.Capability
                            ? "missing compatible provider"
                            : "missing"
                        : !provider.Enabled
                            ? "disabled"
                            : !dep.Capability && !dep.Matches(provider.Manifest.Version)
                                ? $"installed {provider.Manifest.Version}"
                                : null;
                if (error != null)
                    Errors.TryAdd(entry, $"Requires {dep.Id} {dep.Range} · {error}");
                else
                    predecessors[entry].Add(provider!);
            }
            foreach (var other in pending)
                if (entry.Manifest.After.Contains(other.Id) || other.Manifest.Before.Contains(entry.Id))
                    predecessors[entry].Add(other);
        }
        while (pending.Count > 0)
        {
            pending.RemoveAll(Errors.ContainsKey);
            if (pending.Count == 0)
                break;
            foreach (var entry in pending)
            foreach (var dep in entry.Manifest.Dependencies.Where(d => !d.Optional))
                if (Provider(dep) is { } q)
                {
                    if (Errors.TryGetValue(q, out var reason))
                        Errors.TryAdd(entry, $"Requires {dep.Id} · {reason}");
                    else if (dep.Capability)
                        predecessors[entry].Add(q);
                }
            if (pending.Any(Errors.ContainsKey))
                continue;
            var ready = pending.Where(e => !predecessors[e].Any(pending.Contains)).ToList();
            if (ready.Count == 0)
            {
                var path = new List<PluginEntry>();
                var current = pending[0];
                while (!path.Contains(current))
                {
                    path.Add(current);
                    current = predecessors[current].First(pending.Contains);
                }
                var cycle = path.Skip(path.IndexOf(current)).ToArray();
                var error =
                    "Dependency or ordering cycle: "
                    + string.Join(" → ", cycle.Append(current).Select(e => e.Id));
                foreach (var item in cycle)
                    Errors[item] = error;
                continue;
            }
            var next = ready.FirstOrDefault(e =>
                !e.Manifest.Dependencies.Any(d => d.Optional && Provider(d) is { } q && pending.Contains(q))
            ) ?? ready[0];
            Order.Add(next);
            pending.Remove(next);
        }
    }
}
