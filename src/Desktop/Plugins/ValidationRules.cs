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

    /// <summary>True if this batch could not complete its checks.</summary>
    public bool Failed { get; internal set; }

    /// <summary>Report a rule exception to the provider and stop using this batch.</summary>
    public void Fail(Exception error)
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

partial class Editor
{
    /// <summary>True when at least one validation rule is registered. Check after initialization.</summary>
    public bool HasValidationRules => plugins.Resolve(p => p.Rules).Any();

    /// <summary>Capture the active checks on the UI thread. Invoke each factory on the thread that owns the document.</summary>
    public Func<Document, ValidationBatch>[] CaptureValidationRules()
    {
        var rules = plugins.Resolve(p => p.Rules).ToArray();
        var factories = new Func<Document, ValidationBatch>[rules.Length];
        for (var i = 0; i < rules.Length; i++)
        {
            var (owner, id, rule) = rules[i];
            var key = "validation/" + id;
            Func<Document, ValidationBatch>? begin = null;
            if (owner.Active)
                owner.Attempt(key, () => begin = rule.Capture(this));
            factories[i] = doc =>
            {
                ValidationBatch? batch = null;
                if (begin == null || !owner.Attempt(key, () => batch = begin(doc)) || batch == null)
                    return new ValidationBatch(_ => []) { Failed = true };
                batch.ReportFailure = error => owner.Fault(key, error);
                return batch;
            };
        }
        return factories;
    }
}
