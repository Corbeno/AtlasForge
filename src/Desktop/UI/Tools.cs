using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AtlasForge;

/// <summary>Settings applied on tool activation.</summary>
/// <param name="AllowOverview">Keep receiving input while overview tiles are visible.</param>
/// <param name="PreserveSelection">Keep selected features when entering this tool.</param>
public sealed record ToolOptions(bool AllowOverview = false, bool PreserveSelection = false)
{
    /// <summary>On a mode switch, skip CanLeave and discard the draft in Deactivate. Tool and zoom changes still check CanLeave.</summary>
    public bool DiscardOnModeSwitch { get; init; }
}

/// <summary>One primary editing tool. Keep gesture state on the tool instance.</summary>
public interface IEditorTool
{
    /// <summary>Return false to block a switch. A null target means leaving for overview. FinishTool and explicit discard bypass this check.</summary>
    bool CanLeave(Editor editor, string? target) => this is not IPendingOperation { IsPending: true };

    /// <summary>Prepare for input after the previous tool leaves.</summary>
    /// <param name="editor">Window where the tool was selected. Start a fresh gesture here.</param>
    void Activate(Editor editor) { }

    /// <summary>Handle pointer events and keys. Mark handled events to stop propagation.</summary>
    /// <param name="editor">Window receiving input. Use its Surface for pointer coordinates.</param>
    /// <param name="args">Check the event type and set Handled when you consume it. Unhandled events reach other plugins.</param>
    void Input(Editor editor, RoutedEventArgs args);

    /// <summary>Discard an unfinished gesture when pointer capture ends.</summary>
    /// <param name="editor">Window whose map lost pointer capture. The tool can still be selected.</param>
    void CaptureLost(Editor editor) { }

    /// <summary>Handle a cancellation request, for example from a keyboard command.</summary>
    /// <param name="editor">By default this exits the tool. Override to cancel one step while keeping the tool active.</param>
    void Cancel(Editor editor) => editor.FinishTool();

    /// <summary>Release state on exit, including document replacement and close.</summary>
    /// <param name="editor">Window leaving this tool. Stop previews and detach any handlers added during activation.</param>
    void Deactivate(Editor editor) { }
}

/// <summary>Optional tool contract for an unfinished operation. The editor checks it before closing.</summary>
public interface IPendingOperation
{
    /// <summary>Whether leaving the document would lose work.</summary>
    bool IsPending { get; }

    /// <summary>Whether the operation is ready to apply.</summary>
    bool CanCommit { get; }

    /// <summary>Apply the completed work to the document.</summary>
    void Commit();

    /// <summary>Discard this preview without changing the document.</summary>
    void Cancel();

    /// <summary>World positions that other overlays should leave visible.</summary>
    IEnumerable<Avalonia.Point> PreviewPoints => [];

    /// <summary>Optional temporary map geometry and its coordinate origin. VectorMap draws
    /// it with the map fills, strokes and points. Request a map frame when the preview changes.</summary>
    (Cell Cell, Mesh Mesh)? PreviewMesh => null;
}

partial class Editor
{
    (PluginEntry Owner, IEditorTool Tool, ToolOptions Options)? activeTool;

    /// <summary>Registered tool IDs for this window.</summary>
    public IEnumerable<string> Tools => plugins.ToolIds;

    /// <summary>Selected tool ID, or null when no tool is active.</summary>
    public string? ActiveTool { get; private set; }

    /// <summary>Tool receiving input, or null when no tool is active.</summary>
    public IEditorTool? CurrentTool => activeTool?.Tool;

    /// <summary>Enter a registered tool if editing is available and pending input is valid.</summary>
    /// <param name="id">Name passed to PluginBuilder.Tool.</param>
    /// <returns>True if activated. A missing tool, busy editor, overview mode, invalid input or activation error returns false.</returns>
    /// <remarks>Pending tools block switches by default. Call FinishTool() to leave the tool.</remarks>
    public bool ActivateTool(string id)
    {
        if (
            IsBusy
            || plugins.Tool(id) is not { } next
            || next.Owner.Suspended($"tool/{id}")
            || (Camera.Overview && !next.Options.AllowOverview)
            || !CanLeaveTool(id)
            || !ApplyPendingEdits()
        )
            return false;
        ResetTool(id);
        return ActiveTool == id;
    }

    bool CanLeaveTool(string? target)
    {
        if (activeTool is not { } current)
            return true;
        if (current.Owner.Suspended($"tool/{ActiveTool}/leave"))
            return false;
        try
        {
            return current.Tool.CanLeave(this, target);
        }
        catch (Exception ex)
        {
            current.Owner.Fault($"tool/{ActiveTool}/leave", ex);
            return false;
        }
    }

    /// <summary>Return to the default tool, or no tool if none was registered.</summary>
    /// <param name="preserveSelection">Keep the current selection when returning to the default tool.</param>
    public void FinishTool(bool preserveSelection = false)
    {
        if (ApplyPendingEdits())
            ResetTool(preserveSelection: preserveSelection);
    }

    /// <summary>Ask the current tool to cancel. The tool decides whether to exit.</summary>
    public void CancelTool() => InvokeTool(t => t.Cancel(this));

    void DeactivateTool()
    {
        if (activeTool is not { } entry)
            return;
        var id = ActiveTool;
        activeTool = null;
        ActiveTool = null;
        try
        {
            entry.Tool.Deactivate(this);
        }
        catch (Exception ex)
        {
            entry.Owner.Fault($"tool/{id}/deactivate", ex);
        }
    }

    void InvokeTool(Action<IEditorTool> run)
    {
        if (activeTool is not { } entry)
            return;
        var id = ActiveTool;
        try
        {
            run(entry.Tool);
        }
        catch (Exception ex)
        {
            entry.Owner.Fault($"tool/{id}", ex);
            if (ActiveTool == id)
                DeactivateTool();
        }
    }

    internal void RouteInput(RoutedEventArgs args)
    {
        plugins.Input(this, args, true);
        if (
            !args.Handled
            && activeTool != null
            && args.Source is not TextBox
            && (!Camera.Overview || activeTool.Value.Options.AllowOverview)
        )
            InvokeTool(tool => tool.Input(this, args));
        if (!args.Handled)
            plugins.Input(this, args, false);
    }
}
