using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtlasForge;

internal sealed class PluginEntry(string id, string name, Func<IAtlasPlugin> create, string? digest = null)
{
    public string Id => id;
    public string Name => name;
    public Func<IAtlasPlugin> Create => create;
    public bool Bundled => digest == null;
    public string StateKey => digest ?? id;
    public bool Enabled = digest == null;
    public bool Active;
    public string? Error;

    public void Fail(Exception ex)
    {
        Error = ex.GetBaseException().Message;
        Program.Log($"{Id}: {ex}");
    }
}

internal sealed class PluginStore
{
    readonly string root;
    string StatePath => Path.Combine(root, "plugins.json");
    string Folder => Path.Combine(root, "plugins");
    Dictionary<string, bool> state = new();
    public List<PluginEntry> Entries { get; } = BundledPlugins.Create();
    public string? Warning { get; private set; }

    public PluginStore(string root, bool defaultsOnly = false)
    {
        this.root = root;
        if (defaultsOnly)
            return;
        try
        {
            if (File.Exists(StatePath))
                state = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllBytes(StatePath))
                    ?? new();
            if (Directory.Exists(Folder))
                foreach (var path in Directory.EnumerateFiles(Folder, "*.dll").Order(StringComparer.Ordinal))
                    try
                    {
                        Entries.Add(Read(path));
                    }
                    catch (Exception ex)
                    {
                        Warning = Path.GetFileName(path) + " · " + ex.Message;
                    }
        }
        catch (Exception ex)
        {
            Warning = ex.Message;
        }
        foreach (var entry in Entries)
            entry.Enabled = state.GetValueOrDefault(entry.StateKey, entry.Bundled);
    }

    public string? Toggle(PluginEntry entry, bool enabled)
    {
        var next = new Dictionary<string, bool>(state) { [entry.StateKey] = enabled };
        var error = PreferenceFile.Write(StatePath, JsonSerializer.SerializeToUtf8Bytes(next));
        if (error == null)
        {
            entry.Enabled = enabled;
            state = next;
        }
        return error;
    }

    const int Limit = 32 * 1024 * 1024;

    PluginEntry Read(string path)
    {
        if (new FileInfo(path).Length > Limit)
            throw new InvalidDataException("Plugin exceeds 32 MiB.");
        // Inspect metadata only. No assembly load or module initializer before opt-in.
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
            throw new InvalidDataException("Expected a .NET plugin DLL.");
        var metadata = pe.GetMetadataReader();
        var name = metadata.GetString(metadata.GetAssemblyDefinition().Name);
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
        if (!Regex.IsMatch(name, @"\A[A-Za-z][A-Za-z0-9_.-]{0,99}\z") || name.EndsWith('.'))
            throw new InvalidDataException("Invalid assembly name.");
        var id = "user." + name;
        if (Entries.Any(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Already installed: " + name);
        var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        IAtlasPlugin Load()
        {
            var bytes = File.ReadAllBytes(Path.Combine(Folder, id + ".dll"));
            if (Convert.ToHexString(SHA256.HashData(bytes)) != digest)
                throw new InvalidDataException("Plugin changed. Restart to review.");
            var assembly = new AssemblyLoadContext(id).LoadFromStream(new MemoryStream(bytes));
            var type = assembly
                .GetExportedTypes()
                .SingleOrDefault(t => t.IsClass && !t.IsAbstract && typeof(IAtlasPlugin).IsAssignableFrom(t))
                ?? throw new InvalidDataException("Expected one public IAtlasPlugin class.");
            return (IAtlasPlugin)Activator.CreateInstance(type)!;
        }
        return new(id, name, Load, digest);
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
                    if (target.Length + count > Limit)
                        throw new InvalidDataException("Plugin exceeds 32 MiB.");
                    target.Write(buffer, 0, count);
                }
            }
            var entry = Read(temp);
            File.Move(temp, Path.Combine(Folder, entry.Id + ".dll"));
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
        async Task Git(params string[] args)
        {
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = temp.FullName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
            };
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            info.Environment["GIT_ALLOW_PROTOCOL"] = "https";
            foreach (var arg in args)
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new IOException("Could not start Git.");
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
        }
        try
        {
            await Git("clone", "--bare", "--depth=1", "--", uri.AbsoluteUri, "repo");
            await Git("-C", "repo", "archive", "--format=zip", "--output=../plugin.zip", "HEAD", "*.dll");
            using var zip = ZipFile.OpenRead(Path.Combine(temp.FullName, "plugin.zip"));
            var entries = zip
                .Entries.Where(e =>
                    e.FullName == e.Name && e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                )
                .ToArray();
            if (entries.Length != 1)
                throw new InvalidDataException("Expected one plugin DLL at the repository root.");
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
