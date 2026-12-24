namespace AtlasForge;

/// <summary>A finding on the checked object. Category groups findings in the validation panel.</summary>
public sealed record OsmIssue(Key Key, string Category, string Message, bool Error)
{
    /// <summary>Optional group to select and recheck together. Include the primary object.</summary>
    public Key[]? Related { get; init; }
}

/// <summary>Checks for one document revision. Treat the document and features as read-only.</summary>
public sealed class ValidationBatch(Func<Feature, IEnumerable<OsmIssue>> check)
{
    internal Action<Exception>? ReportFailure;
    internal bool Failed;

    internal void Fail(Exception error)
    {
        Failed = true;
        ReportFailure?.Invoke(error);
    }

    /// <summary>Return issues for the supplied feature.</summary>
    public Func<Feature, IEnumerable<OsmIssue>> Check { get; } = check;

    /// <summary>Add nearby or otherwise dependent objects to an incremental check.</summary>
    public Action<DocumentChange, IReadOnlySet<Key>, Action<Key>>? IncludeAffected { get; init; }

    /// <summary>Remember silent objects that may need rechecking when missing members download.</summary>
    public Func<Feature, bool>? Watch { get; init; }
}

public sealed partial class PluginBuilder
{
    internal readonly record struct RuleRegistration(Func<Editor, Func<Document, ValidationBatch>> Capture);

    internal readonly Dictionary<string, RuleRegistration?> Rules = [];

    /// <summary>Register a read-only check for edits and full scans. Scans run on a worker.</summary>
    public void ValidationRule(string id, Func<Document, Feature, IEnumerable<OsmIssue>> check) =>
        ValidationRule(id, _ => doc => new(feature => check(doc, feature)));

    /// <summary>Capture settings on the UI thread, then build checks on the document's owning thread.</summary>
    public void ValidationRule(string id, Func<Editor, Func<Document, ValidationBatch>> capture) =>
        Rules[id] = new RuleRegistration(capture);

    /// <summary>Disable an earlier registration by ID.</summary>
    public void RemoveValidationRule(string id) => Rules[id] = null;
}
