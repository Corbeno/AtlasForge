using System.IO.Compression;
using System.Text.Json;

namespace AtlasForge;

internal sealed record SessionInfo(
    string Name,
    bool Local,
    double X,
    double Y,
    double Zoom,
    Key[] Selection,
    bool Paused = false
);

// Each running editor owns one slot. The OS releases the lease even on process termination.
internal sealed class RecoverySlot : IDisposable
{
    readonly FileStream lease;
    readonly string path;
    string Journal => path + ".log";
    long validLength;
    bool discarded;
    public bool IncompleteTail { get; private set; }
    public bool NeedsCheckpoint => validLength >= 8 * 1024 * 1024;

    public static DateTime LastWrite(string file)
    {
        var log = File.GetLastWriteTime(file + ".log");
        var snapshot = File.GetLastWriteTime(file);
        return log > snapshot ? log : snapshot;
    }

    string Staging => path + ".tmp";

    public RecoverySlot(string path)
    {
        this.path = path;
        lease = new FileStream(
            path + ".lock",
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            1,
            FileOptions.DeleteOnClose
        );
    }

    public void Dispose()
    {
        try
        {
            if (discarded)
                File.Delete(Journal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PluginHost.Log($"Could not remove recovery log: {ex.Message}");
        }
        finally
        {
            lease.Dispose();
        }
    }

    public static RecoverySlot Create(string folder)
    {
        Directory.CreateDirectory(folder);
        return new(Path.Combine(folder, $"{Guid.NewGuid():N}.afsession"));
    }

    public static IEnumerable<string> Available(string folder)
    {
        if (!Directory.Exists(folder))
            yield break;
        foreach (
            var file in Directory
                .GetFiles(folder, "*.afsession*")
                .Where(f =>
                    f.EndsWith(".afsession", StringComparison.Ordinal)
                    || f.EndsWith(".afsession.tmp", StringComparison.Ordinal)
                )
                .OrderByDescending(LastWrite)
        )
        {
            var staging = file.EndsWith(".afsession.tmp", StringComparison.Ordinal);
            try
            {
                using var slot = new RecoverySlot(staging ? file[..^4] : file);
                if (staging)
                    File.Delete(file);
            }
            catch (IOException)
            {
                continue;
            }
            if (!staging && File.Exists(file))
                yield return file;
        }
    }

    public void Stage(SessionInfo info, Action<Stream> write)
    {
        using var stream = new FileStream(Staging, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var header = archive.CreateEntry("session.json").Open())
                JsonSerializer.Serialize(header, info);
            using var data = archive.CreateEntry("document.json", CompressionLevel.Fastest).Open();
            write(data);
        }
        stream.Flush(true);
    }

    public void Publish()
    {
        File.Move(Staging, path, true);
        // Readers skip batches already included if the process dies between these operations.
        validLength = 0;
        File.Delete(Journal);
    }

    public void Cancel() => File.Delete(Staging);

    public void Discard()
    {
        File.Delete(path);
        discarded = true;
    }

    // One compressed frame per batch. A kill during append leaves the preceding frames readable.
    public void Append(SessionInfo info, IReadOnlyList<DocumentChange> changes)
    {
        using var payload = new MemoryStream();
        using (var zip = new GZipStream(payload, CompressionLevel.Fastest, leaveOpen: true))
        {
            using var writer = new BinaryWriter(zip, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write(JsonSerializer.Serialize(info));
            Document.WriteChanges(zip, changes);
        }
        using var file = new FileStream(
            Journal,
            FileMode.OpenOrCreate,
            FileAccess.Write,
            FileShare.Read | FileShare.Delete
        );
        if (file.Length < validLength)
            throw new InvalidDataException("Recovery log was shortened.");
        if (file.Length != validLength)
            file.SetLength(validLength);
        file.Position = validLength;
        using var frame = new BinaryWriter(file);
        frame.Write(changes[^1].Revision);
        frame.Write(checked((int)payload.Length));
        payload.WriteTo(file);
        file.Flush(true);
        validLength = file.Position;
        IncompleteTail = false;
    }

    SessionInfo Replay(Document doc, SessionInfo info)
    {
        if (!File.Exists(Journal))
            return info;
        using var file = File.OpenRead(Journal);
        using var reader = new BinaryReader(file);
        validLength = 0;
        var baseline = doc.Revision;
        while (file.Length - file.Position >= sizeof(long) + sizeof(int))
        {
            var revision = reader.ReadInt64();
            var size = reader.ReadInt32();
            if (size <= 0 || size > file.Length - file.Position)
                break;
            if (revision <= baseline)
                file.Position += size;
            else
            {
                var previous = doc.Revision;
                try
                {
                    using var payload = new MemoryStream(reader.ReadBytes(size), writable: false);
                    using var zip = new GZipStream(payload, CompressionMode.Decompress);
                    using var batch = new BinaryReader(zip);
                    var view = ParseInfo(JsonSerializer.Deserialize<SessionInfo>(batch.ReadString()));
                    doc.ReplayChanges(zip);
                    if (revision != doc.Revision)
                        throw new InvalidDataException("Incomplete recovery log.");
                    info = view;
                }
                catch (Exception ex)
                    when (previous == doc.Revision
                        && ex is InvalidDataException or JsonException or EndOfStreamException
                    )
                {
                    // A torn write can leave a complete length header but an invalid gzip payload.
                    // Only keep the prefix if no part of this batch has been applied.
                    break;
                }
            }
            validLength = file.Position;
        }
        IncompleteTail = validLength != file.Length;
        return info;
    }

    public SessionInfo Describe()
    {
        using var archive = ZipFile.OpenRead(path);
        using var header = archive.GetEntry("session.json")?.Open() ?? throw new InvalidDataException();
        return ParseInfo(JsonSerializer.Deserialize<SessionInfo>(header));
    }

    static SessionInfo ParseInfo(SessionInfo? info)
    {
        if (info?.Name == null || info.Selection == null || !double.IsFinite(info.X + info.Y + info.Zoom))
            throw new InvalidDataException("Invalid session details.");
        return info;
    }

    public SessionInfo Read(Document doc, SessionInfo info)
    {
        using var archive = ZipFile.OpenRead(path);
        using var data = archive.GetEntry("document.json")?.Open() ?? throw new InvalidDataException();
        doc.LoadCheckpoint(data);
        info = Replay(doc, info);
        if (!doc.Dirty)
            throw new InvalidDataException("No unsaved edits in this session.");
        return info;
    }
}
