using System.IO.Compression;
using System.Runtime.InteropServices;

namespace AtlasForge;

// Keep assets and managed libraries in memory. Materialize only the current platform's native files.
internal sealed class PluginPackage
{
    public const int Limit = 256 * 1024 * 1024;
    readonly Dictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Main { get; }

    public PluginPackage(Stream stream, bool metadataOnly)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        if (zip.Entries.Count > 4096)
            throw new InvalidDataException("Too many package files.");
        long remaining = Limit;
        byte[]? main = null;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var path = entry.FullName;
            if (path.EndsWith('/') && entry.Length == 0)
                continue;
            var parts = path.Split('/');
            if (
                parts.Any(v => v is "" or "." or ".." || v.IndexOfAny([':', '\\', '\0']) >= 0)
                || !names.Add(path)
            )
                throw new InvalidDataException("Invalid or duplicate package path: " + path);
            bool root = parts.Length == 1 && path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            if (
                !root
                && !(
                    parts.Length == 2
                    && parts[0] == "lib"
                    && path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                )
                && parts[0] != "assets"
                && !(
                    parts.Length == 3
                    && parts[0] == "runtimes"
                    && System.Text.RegularExpressions.Regex.IsMatch(
                        parts[2],
                        @"\A[a-zA-Z0-9_+-][a-zA-Z0-9_+.\-]*[a-zA-Z0-9]\z"
                    )
                )
            )
                throw new InvalidDataException("Unsupported package file: " + path);
            if (entry.Length > remaining)
                throw new InvalidDataException("Expanded package exceeds 256 MiB.");
            remaining -= entry.Length;
            if (!root && metadataOnly)
                continue;
            var bytes = new byte[(int)entry.Length];
            using var input = entry.Open();
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1)
                throw new InvalidDataException("Invalid package size.");
            if (root)
            {
                if (main != null)
                    throw new InvalidDataException("Expected one root plugin DLL.");
                main = bytes;
            }
            else
                files.Add(path, bytes);
        }
        Main = main ?? throw new InvalidDataException("Missing root plugin DLL.");
    }

    public Stream? Open(string path) =>
        files.TryGetValue(path, out var bytes) ? new MemoryStream(bytes, false) : null;

    readonly Lazy<DirectoryInfo> native = new(() => Directory.CreateTempSubdirectory("AtlasForge-native-"));

    public string? Native(string name)
    {
        if (Path.GetFileName(name) != name)
            return null;
        var prefix = "runtimes/" + RuntimeInformation.RuntimeIdentifier + "/";
        var variants = OperatingSystem.IsWindows()
            ? new[] { name, name + ".dll" }
            : new[] { name, name + ".so", "lib" + name + ".so" };
        var match = variants.FirstOrDefault(n => files.ContainsKey(prefix + n));
        if (match == null)
            return null;
        lock (native)
        {
            if (!native.IsValueCreated)
            {
                var dir = native.Value;
                foreach (
                    var (path, bytes) in files.Where(pair =>
                        pair.Key.StartsWith(prefix, StringComparison.Ordinal)
                    )
                )
                {
                    using var target = new FileStream(
                        Path.Combine(dir.FullName, Path.GetFileName(path)),
                        FileMode.CreateNew
                    );
                    target.Write(bytes);
                }
                AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                {
                    try
                    {
                        dir.Delete(true);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                };
            }
            return Path.Combine(native.Value.FullName, match);
        }
    }
}
