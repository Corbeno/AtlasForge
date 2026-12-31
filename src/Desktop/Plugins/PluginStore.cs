using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

namespace AtlasForge;

internal sealed class PluginEntry(string id, string name, Func<IAtlasPlugin> create, string? digest = null)
{
    public PluginManifest Manifest { get; init; } = new(id, name, new Version(1, 0, 0), "", "", []);
    public string? InstalledPath { get; init; }
    public string AssemblyName { get; init; } = id;
    public Assembly? Assembly;
    public PluginPackage? Package;
    public HashSet<string> Preferred { get; } = [];
    public Dictionary<string, PluginEntry> Capabilities { get; } = new();
    public readonly Dictionary<string, PluginEntry> Providers = new();
    public string Id { get; } = id;
    public string Name { get; } = name;
    public Func<IAtlasPlugin> Create => create;
    public bool Bundled => digest == null;
    public string StateKey => digest ?? Id;
    public bool Enabled = digest == null;
    public bool Active;
    public PluginState State;
    public string? Error;

    readonly System.Collections.Concurrent.ConcurrentDictionary<string, PluginFault> failures = new();
    internal IEnumerable<PluginFault> Faults => failures.Values;

    internal bool Suspended(string key) => failures.TryGetValue(key, out var fault) && fault.Suspended;

    internal void Fault(string key, Exception ex, bool pause = false)
    {
        Error = ex.GetBaseException().Message;
        var fault = failures.AddOrUpdate(
            key,
            k => new PluginFault(Id, k, 1, ex.GetBaseException().Message) { Pause = pause },
            (_, old) =>
                old.Suspended
                    ? old
                    : old with
                    {
                        Count = old.Count + 1,
                        Message = ex.GetBaseException().Message,
                    }
        );
        PluginHost.Log($"{Id} {key} ({fault.Count}): {ex}");
    }

    internal void Retry()
    {
        if (!failures.IsEmpty)
            Error = null;
        failures.Clear();
    }

    internal bool Attempt(string key, Action action) => Attempt(key, static run => run(), action);

    internal bool Attempt<T>(string key, Action<T> action, T argument)
    {
        if (Suspended(key))
            return false;
        try
        {
            action(argument);
            return true;
        }
        catch (Exception ex)
        {
            Fault(key, ex);
            return false;
        }
    }

    public void Fail(Exception ex)
    {
        Error = ex.GetBaseException().Message;
        PluginHost.Log($"{Id}: {ex}");
    }
}

internal sealed class PluginStore
{
    readonly string root;
    string StatePath => Path.Combine(root, "plugins.json");
    string Folder => Path.Combine(root, "plugins");
    Dictionary<string, bool> state = new();
    public List<PluginEntry> Entries { get; } = [];
    public string? Warning { get; private set; }

    public PluginStore(string root, bool defaultsOnly = false, bool includeBundled = true)
    {
        this.root = root;
        if (includeBundled)
            foreach (var name in BundledPlugins.Names)
            {
                try
                {
                    var entry = Read(BundledPlugins.PathFor(name), true);
                    if (entry.AssemblyName != name)
                        throw new InvalidDataException("Wrong bundled assembly name.");
                    Entries.Add(entry);
                }
                catch (Exception ex)
                {
                    Warn(name + " · " + ex.Message);
                }
            }
        if (defaultsOnly)
            return;
        try
        {
            if (File.Exists(StatePath))
                state = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllBytes(StatePath))
                    ?? new();
            if (Directory.Exists(Folder))
                foreach (
                    var path in Directory
                        .EnumerateFiles(Folder)
                        .Where(IsPluginFile)
                        .Order(StringComparer.Ordinal)
                )
                    try
                    {
                        Entries.Add(Read(path));
                    }
                    catch (Exception ex)
                    {
                        Warn(Path.GetFileName(path) + " · " + ex.Message);
                    }
        }
        catch (Exception ex)
        {
            Warn(ex.Message);
        }
        foreach (var entry in Entries)
        {
            entry.Enabled = state.GetValueOrDefault(entry.StateKey, entry.Bundled);
            foreach (var capability in entry.Manifest.Capabilities.Keys)
                if (state.GetValueOrDefault($"provider:{capability}:{entry.Id}"))
                    entry.Preferred.Add(capability);
        }
    }

    public IEnumerable<(string Capability, string Id)> Preferences
    {
        get
        {
            foreach (var (key, value) in state)
                if (
                    value
                    && key.StartsWith("provider:", StringComparison.Ordinal)
                    && key.Split(':') is [_, var capability, var id]
                )
                    yield return (capability, id);
        }
    }

    public string ProviderSelection =>
        string.Join("|", Preferences.Select(p => p.Capability + ":" + p.Id).Order());

    public string? SelectProvider(string capability, PluginEntry? selected)
    {
        var current = new PluginPlan(Entries);
        if (selected != null && !current.Choices(capability).Contains(selected))
            return $"{selected.Name} is unavailable. Enable a compatible provider first.";
        var previous = Entries.Where(e => e.Preferred.Contains(capability)).ToArray();
        try
        {
            foreach (var entry in previous)
                entry.Preferred.Remove(capability);
            selected?.Preferred.Add(capability);
            var proposed = new PluginPlan(Entries);
            if (current.Order.FirstOrDefault(proposed.Errors.ContainsKey) is { } blocked)
                return $"That choice would block {blocked.Name}.";
        }
        finally
        {
            selected?.Preferred.Remove(capability);
            foreach (var entry in previous)
                entry.Preferred.Add(capability);
        }
        var next = new Dictionary<string, bool>(state);
        foreach (
            var key in next
                .Keys.Where(k => k.StartsWith("provider:" + capability + ":", StringComparison.Ordinal))
                .ToArray()
        )
            next.Remove(key);
        if (selected != null)
            next[$"provider:{capability}:{selected.Id}"] = true;
        var error = PreferenceFile.Write(StatePath, JsonSerializer.SerializeToUtf8Bytes(next));
        if (error != null)
            return error;
        state = next;
        foreach (var entry in Entries)
            entry.Preferred.Remove(capability);
        selected?.Preferred.Add(capability);
        return null;
    }

    void Warn(string text)
    {
        PluginHost.Log(text);
        Warning = Warning == null ? text : Warning + "\n" + text;
    }

    public IReadOnlyList<PluginEntry> ChangesFor(PluginEntry target, bool enable)
    {
        // Re-plan without the target. A replacement provider can itself depend on
        // the plugin being disabled. Leave previously blocked entries untouched.
        if (!enable)
        {
            if (!target.Enabled)
                return [];
            var current = new PluginPlan(Entries);
            var remaining = new PluginPlan(Entries.Where(e => e != target));
            return current
                .Order.AsEnumerable()
                .Reverse()
                .Where(remaining.Errors.ContainsKey)
                .Append(target)
                .ToArray();
        }
        var plan = new PluginPlan(Entries);
        var result = new List<PluginEntry>();
        var visiting = new HashSet<PluginEntry>();
        var visited = new HashSet<PluginEntry>();
        void Visit(PluginEntry entry)
        {
            if (!visiting.Add(entry))
                throw new InvalidOperationException($"Required dependency cycle at {entry.Name}.");
            if (!visited.Add(entry))
            {
                visiting.Remove(entry);
                return;
            }
            if (!entry.Manifest.Compatible)
                throw new InvalidOperationException(
                    $"{entry.Name} requires SDK {entry.Manifest.Api}. Installed SDK {PluginHost.ApiVersion}."
                );
            foreach (var dep in entry.Manifest.Dependencies.Where(d => !d.Optional))
            {
                var provider = plan.Provider(dep) ?? PluginPlan.Resolve(Entries, dep, true);
                if (provider == null || !dep.Capability && !dep.Matches(provider.Manifest.Version))
                    throw new InvalidOperationException(
                        $"{entry.Name} requires {dep.Id} {dep.Range}. "
                            + (
                                provider == null
                                    ? "Install it first."
                                    : $"Installed version is {provider.Manifest.Version}."
                            )
                    );
                Visit(provider);
            }
            visiting.Remove(entry);
            if (!entry.Enabled)
                result.Add(entry);
        }
        Visit(target);
        return result;
    }

    public string? Toggle(PluginEntry entry, bool enabled) => SetEnabled([entry], enabled);

    public string? SetEnabled(IEnumerable<PluginEntry> entries, bool enabled)
    {
        var changes = entries.ToArray();
        var next = new Dictionary<string, bool>(state);
        foreach (var entry in changes)
            next[entry.StateKey] = enabled;
        var error = PreferenceFile.Write(StatePath, JsonSerializer.SerializeToUtf8Bytes(next));
        if (error == null)
        {
            foreach (var entry in changes)
                entry.Enabled = enabled;
            state = next;
        }
        return error;
    }

    static bool IsPluginFile(string path) =>
        path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".afplugin", StringComparison.OrdinalIgnoreCase);

    const int Limit = 32 * 1024 * 1024;

    PluginEntry Read(string path, bool bundled = false)
    {
        if (new FileInfo(path).Length > PluginPackage.Limit)
            throw new InvalidDataException("File exceeds 256 MiB.");
        // Inspect metadata only. No assembly load or module initializer before opt-in.
        using var stream = File.OpenRead(path);
        var packaged = !bundled && stream.ReadByte() == 'P' && stream.ReadByte() == 'K';
        stream.Position = 0;
        if (!packaged && stream.Length > Limit)
            throw new InvalidDataException("Plugin DLL exceeds 32 MiB.");
        using var main = packaged ? new MemoryStream(new PluginPackage(stream, true).Main) : null;
        using var pe = new PEReader((Stream?)main ?? stream, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata)
            throw new InvalidDataException("Expected a .NET plugin DLL.");
        var metadata = pe.GetMetadataReader();
        var name = metadata.GetString(metadata.GetAssemblyDefinition().Name);
        var manifest = PluginManifest.Read(metadata);
        bool ImplementsPlugin(TypeDefinition type)
        {
            foreach (var implementation in type.GetInterfaceImplementations())
            {
                var handle = metadata.GetInterfaceImplementation(implementation).Interface;
                if (handle.Kind != HandleKind.TypeReference)
                    continue;
                var contract = metadata.GetTypeReference((TypeReferenceHandle)handle);
                if (
                    metadata.GetString(contract.Namespace) == "AtlasForge"
                    && metadata.GetString(contract.Name) == nameof(IAtlasPlugin)
                )
                    return true;
            }
            return false;
        }
        var candidates = metadata
            .TypeDefinitions.Select(metadata.GetTypeDefinition)
            .Where(t =>
                (t.Attributes & (TypeAttributes.VisibilityMask | TypeAttributes.Abstract))
                    == TypeAttributes.Public
                && ImplementsPlugin(t)
            )
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidDataException("Expected one public class implementing AtlasForge.IAtlasPlugin.");
        if (
            Entries.Any(e =>
                e.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase)
                || e.AssemblyName.Equals(name, StringComparison.OrdinalIgnoreCase)
            )
        )
            throw new InvalidDataException("Duplicate plugin ID or assembly name: " + manifest.Id);
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("Missing assembly name.");
        var candidate = candidates[0];
        var ns = metadata.GetString(candidate.Namespace);
        var typeName = (ns.Length == 0 ? "" : ns + ".") + metadata.GetString(candidate.Name);
        stream.Position = 0;
        var digest = bundled ? null : Convert.ToHexString(SHA256.HashData(stream));
        var installed =
            Path.GetExtension(path) == ".tmp"
                ? Path.Combine(Folder, "user." + manifest.Id + (packaged ? ".afplugin" : ".dll"))
                : path;
        PluginEntry entry = null!;
        IAtlasPlugin Load()
        {
            if (entry.Assembly == null)
            {
                if (bundled)
                {
                    entry.Assembly = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a =>
                        a.GetName().Name == name
                    ) ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(installed);
                }
                else
                {
                    var bytes = File.ReadAllBytes(installed);
                    if (Convert.ToHexString(SHA256.HashData(bytes)) != digest)
                        throw new InvalidDataException("Plugin changed. Restart to review.");
                    if (packaged)
                    {
                        entry.Package = new PluginPackage(new MemoryStream(bytes), false);
                        bytes = entry.Package.Main;
                    }
                    var context = new PluginContext(entry, Entries);
                    entry.Assembly = context.LoadFromStream(new MemoryStream(bytes));
                }
            }
            var type = entry.Assembly.GetType(typeName, true)!;
            return (IAtlasPlugin)Activator.CreateInstance(type)!;
        }
        entry = new(manifest.Id, manifest.Name, Load, digest)
        {
            Manifest = manifest,
            AssemblyName = name,
            InstalledPath = installed,
        };
        return entry;
    }

    public PluginEntry Install(Stream source)
    {
        Directory.CreateDirectory(Folder);
        var temp = Path.Combine(Folder, Guid.NewGuid() + ".tmp");
        try
        {
            using (var target = File.Open(temp, FileMode.CreateNew))
            {
                var buffer = new byte[81920];
                int count;
                while ((count = source.Read(buffer)) > 0)
                {
                    if (target.Length + count > PluginPackage.Limit)
                        throw new InvalidDataException("Plugin exceeds 256 MiB.");
                    target.Write(buffer, 0, count);
                }
            }
            var entry = Read(temp);
            File.Move(temp, entry.InstalledPath!);
            return entry;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal static Uri Repository(string link)
    {
        if (
            !Uri.TryCreate(link, UriKind.Absolute, out var uri)
            || uri.Scheme != "https"
            || uri.UserInfo != ""
            || uri.Query != ""
            || uri.Fragment != ""
        )
            throw new ArgumentException(
                "Enter an HTTPS Git repository URL without credentials or query parameters."
            );
        return uri;
    }

    public async Task<PluginEntry> ImportGit(string link)
    {
        var uri = Repository(link);
        var temp = Directory.CreateTempSubdirectory("atlas-plugin-");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        async Task<string> Git(params string[] args)
        {
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = temp.FullName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            info.Environment["GIT_ALLOW_PROTOCOL"] = "https";
            foreach (var arg in args)
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new IOException("Could not start Git.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                throw new TimeoutException("Git import timed out.");
            }
            if (process.ExitCode != 0)
                throw new IOException((await errors).Trim());
            return await output;
        }
        try
        {
            await Git("clone", "--bare", "--depth=1", "--", uri.AbsoluteUri, "repo");
            var files = (await Git("-C", "repo", "ls-tree", "--name-only", "-z", "HEAD"))
                .Split('\0')
                .Where(IsPluginFile)
                .ToArray();
            if (files.Length != 1)
                throw new InvalidDataException(
                    "Expected one plugin DLL or .afplugin at the repository root."
                );
            await Git(
                "-C",
                "repo",
                "--literal-pathspecs",
                "archive",
                "--format=zip",
                "--output=../plugin.zip",
                "HEAD",
                "--",
                files[0]
            );
            using var zip = ZipFile.OpenRead(Path.Combine(temp.FullName, "plugin.zip"));
            var entries = zip.Entries.Where(e => e.FullName == e.Name && IsPluginFile(e.Name)).ToArray();
            if (entries.Length != 1)
                throw new InvalidDataException(
                    "Expected one plugin DLL or .afplugin at the repository root."
                );
            using var stream = entries[0].Open();
            return Install(stream);
        }
        finally
        {
            // Git for Windows marks packfiles read-only.
            if (OperatingSystem.IsWindows())
                foreach (var file in temp.EnumerateFiles("*", SearchOption.AllDirectories))
                    if (file.IsReadOnly)
                        file.IsReadOnly = false;
            temp.Delete(true);
        }
    }
}
