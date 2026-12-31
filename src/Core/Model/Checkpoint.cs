using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtlasForge.Core;

public partial class Document
{
    sealed record Baseline(Key Key, Feature? Saved);

    sealed record Checkpoint(
        int Version,
        Feature[] Features,
        Feature[] Originals,
        Baseline[] Baselines,
        Step[] Undo,
        Step[] Redo,
        long Next,
        long State,
        long NextState,
        long Revision
    );

    // Keep projected doubles and unprojectable source coordinates without an OSM round trip.
    sealed record StoredFeature(
        Key Key,
        int Version,
        double X,
        double Y,
        IReadOnlyList<long>? Nodes,
        IReadOnlyDictionary<string, string>? Tags,
        IReadOnlyList<Member>? Members,
        string? Action,
        OsmRevision? Revision,
        SourceCoordinates? Source
    );

    sealed class FeatureConverter : JsonConverter<Feature>
    {
        public override Feature Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            // Most nodes have neither tags nor metadata. Keep the common path allocation-light.
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                reader.Read();
                var id = reader.GetInt64();
                reader.Read();
                var version = reader.GetInt32();
                reader.Read();
                var x = reader.GetDouble();
                reader.Read();
                var y = reader.GetDouble();
                if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
                    throw new JsonException();
                return new(Key.N(id), version, new(x, y), []);
            }
            var f = JsonSerializer.Deserialize<StoredFeature>(ref reader, options)!;
            return new(
                f.Key,
                f.Version,
                new(f.X, f.Y),
                f.Nodes == null ? [] : [.. f.Nodes],
                f.Tags == null ? null : new(f.Tags),
                f.Members == null ? null : [.. f.Members],
                f.Action
            )
            {
                Revision = f.Revision,
                Source = f.Source,
            };
        }

        public override void Write(Utf8JsonWriter writer, Feature f, JsonSerializerOptions options)
        {
            if (
                f.Key.Type == Kind.Node
                && f.Tags.Count == 0
                && f.Action == null
                && f.Source == null
                && f.Revision == null
                && f.Nodes.IsEmpty
                && f.Members.IsEmpty
            )
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(f.Key.Id);
                writer.WriteNumberValue(f.Version);
                writer.WriteNumberValue(f.Position.X);
                writer.WriteNumberValue(f.Position.Y);
                writer.WriteEndArray();
                return;
            }
            JsonSerializer.Serialize(
                writer,
                new StoredFeature(
                    f.Key,
                    f.Version,
                    f.Position.X,
                    f.Position.Y,
                    f.Nodes.IsEmpty ? null : f.Nodes,
                    f.Tags.Count == 0 ? null : f.Tags,
                    f.Members.IsEmpty ? null : f.Members,
                    f.Action,
                    f.Revision,
                    f.Source
                ),
                options
            );
        }
    }

    static readonly JsonSerializerOptions checkpointOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new FeatureConverter() },
    };

    /// <summary>Capture map data, save and export baselines and history on the document thread.
    /// Invoke the returned writer on any thread with a writable stream. The stream remains open.</summary>
    public Action<Stream> CaptureCheckpoint()
    {
        var checkpoint = new Checkpoint(
            2,
            Snapshot(false),
            [.. originals.Values],
            [
                .. unsaved.Select(pair => new Baseline(
                    pair.Key,
                    pair.Value.Before ?? pair.Value.DeletedBefore
                )),
            ],
            undo.ToArray(),
            redo.ToArray(),
            next,
            State,
            nextState,
            Revision
        );
        return stream => JsonSerializer.Serialize(stream, checkpoint, checkpointOptions);
    }

    /// <summary>Rebuild an independent document from a trusted checkpoint. Feature rules are supplied by the new owner.</summary>
    /// <param name="stream">Readable stream produced by CaptureCheckpoint. Remains open.</param>
    public void LoadCheckpoint(Stream stream)
    {
        CheckWritable();
        if (Revision != 0 || next != -1)
            throw new InvalidOperationException("Load a checkpoint into a new document.");
        var data = JsonSerializer.Deserialize<Checkpoint>(stream, checkpointOptions);
        if (data?.Version is not (1 or 2))
            throw new InvalidDataException("Unsupported document checkpoint.");
        Merge(data.Features);
        foreach (var f in data.Originals)
            originals.Add(f.Key, f);
        foreach (var baseline in data.Baselines)
            Track(baseline.Key, baseline.Saved, Stored(baseline.Key));
        foreach (var step in data.Undo.Reverse())
            undo.Push(step);
        foreach (var step in data.Redo.Reverse())
            redo.Push(step);
        next = data.Next;
        State = data.State;
        nextState = data.NextState;
        Revision = data.Revision;
    }

    sealed record Delta(
        ChangeKind Kind,
        long Revision,
        string? Origin,
        System.Collections.Immutable.ImmutableArray<Edit> Edits
    );

    /// <summary>Write consecutive changes for replay on a copy of the same document. Start a new checkpoint after a full save.</summary>
    public static void WriteChanges(Stream stream, IReadOnlyList<DocumentChange> changes)
    {
        var records = changes.Select(c => new Delta(
            c.Kind,
            c.Revision,
            c.Origin,
            c.Kind is ChangeKind.Undo or ChangeKind.Redo ? [] : c.Edits
        ));
        JsonSerializer.Serialize(stream, records, checkpointOptions);
    }

    /// <summary>Replay a trusted batch from WriteChanges on a detached document. Discard the copy if replay fails.</summary>
    public void ReplayChanges(Stream stream)
    {
        CheckWritable();
        var records = JsonSerializer.Deserialize<Delta[]>(stream, checkpointOptions)
            ?? throw new InvalidDataException();
        foreach (var change in records)
        {
            if (change.Revision != Revision + 1)
                throw new InvalidDataException("Missing or out-of-order document changes.");
            switch (change.Kind)
            {
                case ChangeKind.Merge:
                    Merge(change.Edits.Select(e => e.After!));
                    break;
                case ChangeKind.Undo:
                case ChangeKind.Redo:
                    History(change.Kind == ChangeKind.Redo);
                    break;
                case ChangeKind.Commit:
                case ChangeKind.Revert:
                    Record([.. change.Edits], change.Kind, change.Origin);
                    break;
                default:
                    throw new InvalidDataException("Unknown document operation.");
            }
            if (Revision != change.Revision)
                throw new InvalidDataException("Change does not match checkpoint.");
        }
    }
}
