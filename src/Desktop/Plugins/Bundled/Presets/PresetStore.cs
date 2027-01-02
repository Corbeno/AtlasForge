using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AtlasForge;

// Only published data is imported. No npm install, lifecycle scripts, or archive paths on disk.
static class PresetStore
{
    const string Registry = "https://registry.npmjs.org/";

    public sealed record Source(string Package, string Bundle, int Major, string License, string[] Files)
    {
        public string LocalFile => Path.Combine(PluginHost.DataRoot, Bundle);

        public Version Installed(PresetCatalog c) => this == Schema ? c.Version : c.Brands.Version;
    }

    public static readonly Source Schema = new(
        "@openstreetmap/id-tagging-schema",
        "iD-presets.zip",
        7,
        "ISC",
        [
            "package.json",
            "LICENSE.md",
            "dist/presets.min.json",
            "dist/fields.min.json",
            "dist/preset_categories.min.json",
            "dist/preset_defaults.min.json",
            "dist/translations/en.min.json",
        ]
    );
    public static readonly Source Brands = new(
        "name-suggestion-index",
        "iD-brands.zip",
        9,
        "BSD-3-Clause",
        ["package.json", "LICENSE.md", "dist/json/nsi.min.json"]
    );
    static readonly HttpClient client = Network.Create();
    const int EntryLimit = 24_000_000;

    public static PresetCatalog Load() => Assemble();

    public static PresetCatalog Bundled => Assemble(bundled: true);

    // Build a new, complete snapshot off the UI thread. An invalid override affects only its own source.
    static PresetCatalog Assemble(Source? replacing = null, Stream? candidate = null, bool bundled = false)
    {
        static JsonElement Json(ZipArchiveEntry entry)
        {
            using var stream = entry.Open();
            return JsonSerializer.Deserialize<JsonElement>(stream);
        }

        T Read<T>(Source source, Func<Version, Func<int, ZipArchiveEntry>, T> parse)
        {
            T Decode(Stream input, Version? min = null)
            {
                using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);
                foreach (var path in source.Files)
                    if (zip.GetEntry(path) is not { Length: > 0 and <= EntryLimit })
                        throw new InvalidDataException("Invalid preset bundle.");
                ZipArchiveEntry Entry(int index) => zip.GetEntry(source.Files[index])!;
                var meta = Json(Entry(0));
                var version = Version.Parse(meta.Str("version"));
                if (meta.Str("name") != source.Package || version.Major != source.Major || version < min)
                    throw new InvalidDataException("Incompatible preset bundle.");
                return parse(version, Entry);
            }
            if (replacing == source)
                return Decode(candidate!);
            using var original = typeof(PresetStore).Assembly.GetManifestResourceStream(
                "AtlasForge." + source.Bundle
            ) ?? throw new InvalidDataException("Missing " + source.Bundle);
            if (!bundled && File.Exists(source.LocalFile))
            {
                try
                {
                    using var archive = new ZipArchive(original, ZipArchiveMode.Read, true);
                    var min = Version.Parse(Json(archive.GetEntry("package.json")!).Str("version"));
                    using var stream = File.OpenRead(source.LocalFile);
                    return Decode(stream, min);
                }
                catch (Exception ex)
                {
                    PluginHost.Log($"Ignoring {source.Bundle}. {ex.Message}");
                }
                original.Position = 0;
            }
            return Decode(original);
        }
        var catalog = Read(Schema, (v, entry) =>
            new PresetCatalog(
                v,
                Json(entry(2)),
                Json(entry(3)),
                Json(entry(4)),
                Json(entry(5)),
                Json(entry(6)).GetProperty("en").GetProperty("presets")
            )
        );
        catalog.Brands = Read(Brands, (v, entry) =>
        {
            // The ZIP tells us the uncompressed size, which Decode checked above.
            // Allocate once so we don't keep growing and copying this large JSON buffer.
            var data = entry(2);
            using var stream = data.Open();
            var bytes = new byte[data.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException("Unexpected brand index length.");
            // Parsing bytes directly requires skipping the optional UTF-8 byte order mark.
            int offset = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
            // BrandIndex copies what it needs. It must not keep any JsonElements
            // because we dispose the document as soon as the index is built.
            using var document = JsonDocument.Parse(bytes.AsMemory(offset));
            return new BrandIndex(catalog, v, document.RootElement);
        });
        return catalog;
    }

    public record Release(Source Source, Version Version, string Integrity);

    public static async Task<Release> Check(Source source, string version, CancellationToken token)
    {
        if (version != "latest" && !Version.TryParse(version, out _))
            throw new ArgumentException("Use a release number or latest.");
        using var response = await client
            .GetAsync(Registry + source.Package.Replace("/", "%2f") + "/" + version, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var data = JsonDocument.Parse(
            await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false)
        );
        var meta = data.RootElement;
        var v = Version.Parse(meta.GetProperty("version").GetString()!);
        if (
            meta.GetProperty("name").GetString() != source.Package
            || v.Major != source.Major
            || v.Build < 0
            || version != "latest" && v.ToString() != version
            || meta.GetProperty("license").GetString() != source.License
        )
            throw new InvalidDataException(
                "Unsupported catalog release. Keep your current presets and check for an AtlasForge upgrade."
            );
        var hash = meta.GetProperty("dist").GetProperty("integrity").GetString()!;
        if (!hash.StartsWith("sha512-", StringComparison.Ordinal))
            throw new InvalidDataException("Missing SHA-512 checksum.");
        return new(source, v, hash);
    }

    public static async Task<PresetCatalog> Install(Release release, string path, CancellationToken token)
    {
        string package = release.Source.Package;
        string url = $"{Registry}{package}/-/{package.Split('/')[^1]}-{release.Version}.tgz";
        byte[] tgz = await client.GetByteArrayAsync(url, token).ConfigureAwait(false);
        return await Task.Run(() => Import(tgz, release, path, token), token).ConfigureAwait(false);
    }

    public static PresetCatalog Import(byte[] input, Release release, string path, CancellationToken token)
    {
        if ("sha512-" + Convert.ToBase64String(SHA512.HashData(input)) != release.Integrity)
            throw new InvalidDataException("Preset download failed the SHA-512 check.");
        using var source = new MemoryStream(input);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            var needed = release.Source.Files.ToHashSet();
            long total = 0;
            while (needed.Count > 0 && tar.GetNextEntry() is { } item)
            {
                token.ThrowIfCancellationRequested();
                if ((total += item.Length) > 250_000_000)
                    throw new InvalidDataException("Schema archive too large.");
                if (!item.Name.StartsWith("package/", StringComparison.Ordinal))
                    continue;
                var name = item.Name[8..];
                if (!needed.Remove(name))
                    continue;
                if (
                    item.EntryType != TarEntryType.RegularFile
                    || item.Length > EntryLimit
                    || item.DataStream == null
                )
                    throw new InvalidDataException("Unexpected schema file.");
                var entry = archive.CreateEntry(name, CompressionLevel.SmallestSize);
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var stream = entry.Open();
                item.DataStream.CopyTo(stream);
            }
            if (needed.Count != 0)
                throw new InvalidDataException("Incomplete preset release.");
        }
        output.Position = 0;
        var catalog = Assemble(
            release.Source,
            output,
            bundled: path == Path.Combine("assets", release.Source.Bundle)
        );
        if (release.Source.Installed(catalog) != release.Version)
            throw new InvalidDataException("Preset release number mismatch.");
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllBytes(temp, output.ToArray());
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
        return catalog;
    }

    public static async Task<int> Refresh(Source source, string version, CancellationToken token = default)
    {
        if (!File.Exists("AtlasForge.csproj"))
            throw new InvalidOperationException("Run from the AtlasForge source folder.");
        var release = await Check(source, version, token);
        var c = await Install(release, Path.Combine("assets", source.Bundle), token);
        Console.WriteLine(
            $"Bundled iD {c.Version} · {c.Presets.Count} presets · NSI {c.Brands.Version} · {c.Brands.All.Length} brands"
        );
        return 0;
    }
}
