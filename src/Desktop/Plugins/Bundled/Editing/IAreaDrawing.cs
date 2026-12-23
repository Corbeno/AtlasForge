using Avalonia;

namespace AtlasForge;

/// <summary>Editing's service for creating independent area tools that use its drawing workflow.</summary>
public interface IAreaToolFactory
{
    /// <summary>Register the returned tool under your own ID. The supplied behavior applies only to that tool.</summary>
    IEditorTool CreateAreaTool(IAreaDrawing behavior);
}

/// <summary>Customize projection, closure and tags for an area tool.</summary>
public interface IAreaDrawing
{
    /// <summary>Adjust the next projected position for both preview and placement.</summary>
    Point Project(IReadOnlyList<Feature> draft, Point candidate) => candidate;

    /// <summary>Optionally insert a final corner before closing.</summary>
    Point? ClosingCorner(IReadOnlyList<Feature> draft) => null;

    /// <summary>Tags committed with the new area.</summary>
    IReadOnlyDictionary<string, string> Tags { get; }

    /// <summary>Whether to select the finished way.</summary>
    bool SelectAfterDrawing => true;

    /// <summary>Clear the completed draft and keep this tool ready to draw another area.</summary>
    bool KeepActiveAfterDrawing => false;
}
