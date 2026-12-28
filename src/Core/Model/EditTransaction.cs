using System.Collections.Immutable;

namespace AtlasForge.Core;

/// <summary>What caused the document revision to change.</summary>
public enum ChangeKind
{
    /// <summary>An edit was applied as one undo step.</summary>
    Commit,

    /// <summary>An earlier step was undone.</summary>
    Undo,

    /// <summary>An undone step was applied again.</summary>
    Redo,

    /// <summary>A file or download supplied new objects.</summary>
    Merge,

    /// <summary>The user restored saved content as a new undo step.</summary>
    Revert,
}

/// <summary>Actual transitions in application order. Deleted OSM records carry Action = "delete".</summary>
/// <param name="Kind">Operation that produced the change.</param>
/// <param name="Revision">Document revision immediately after the operation.</param>
/// <param name="Edits">Old and new values in the direction just applied, including for undo.</param>
/// <param name="Origin">Plugin ID supplied with the edit, or null if none was given.</param>
public sealed record DocumentChange(
    ChangeKind Kind,
    long Revision,
    ImmutableArray<Edit> Edits,
    string? Origin
)
{
    /// <summary>Changed keys plus parents and vertices whose indexed appearance may have changed.</summary>
    public ImmutableArray<Key> AffectedKeys { get; init; } = [];

    /// <summary>Union of the old and new indexed geometry in map coordinates, if any.</summary>
    public Avalonia.Rect? Bounds { get; init; }
}

/// <summary>Stage one atomic undo step against the revision at which work began.</summary>
public sealed class EditTransaction
{
    Document Document { get; }

    /// <summary>Check document identity after an await. A matching document may still have a newer revision.</summary>
    public bool BelongsTo(Document document) => ReferenceEquals(Document, document);

    readonly long revision;
    readonly string? origin;
    readonly Dictionary<Key, Feature> updates = new();
    readonly Dictionary<Key, Feature> deletions = new();
    bool committed;

    internal EditTransaction(Document document, string? origin)
    {
        Document = document;
        revision = document.Revision;
        this.origin = origin;
    }

    /// <summary>Stage a new or replacement feature. Supply each key once across all updates and deletions.</summary>
    /// <param name="feature">New object or updated copy. Preserve the key when modifying an object.</param>
    /// <exception cref="ArgumentException">Another update for this key is already staged.</exception>
    public void Put(Feature feature) => updates.Add(feature.Key, feature);

    /// <summary>Stage removal of the current feature. Update or remove parents that still reference it in this batch.</summary>
    /// <param name="feature">Current object returned by Document.Find. Do not pass a modified copy.</param>
    public void Delete(Feature feature) => deletions.Add(feature.Key, feature);

    /// <summary>Apply the batch once. An invalid batch or changed revision throws InvalidOperationException. For an open window use Editor.Commit instead.</summary>
    /// <remarks>A successful commit consumes the transaction. To cancel before committing, discard the transaction.</remarks>
    public void Commit()
    {
        if (committed)
            throw new InvalidOperationException("Transaction already committed.");
        Document.CommitBatch(updates.Values, deletions.Values, origin, revision);
        committed = true;
    }
}
