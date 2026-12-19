using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtlasForge;

/// <summary>One primary editing tool. Keep gesture state on the tool instance.</summary>
public interface IEditorTool
{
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

    /// <summary>Discard the operation when the user presses Escape.</summary>
    /// <param name="editor">Window that received Escape. Deactivate follows as the editor returns to Select.</param>
    void Cancel(Editor editor) { }

    /// <summary>Release state on exit, including document replacement and close.</summary>
    /// <param name="editor">Window leaving this tool. Stop previews and detach any handlers added during activation.</param>
    void Deactivate(Editor editor) { }
}

partial class Editor
{
    (PluginEntry Owner, IEditorTool Tool)? activeTool;

    /// <summary>Registered tool IDs for this window.</summary>
    public IEnumerable<string> Tools => plugins.ToolIds;

    /// <summary>Selected plugin tool, or null while a built-in tool is active.</summary>
    public string? ActiveTool { get; private set; }

    /// <summary>Enter a registered tool if editing is available and pending input is valid.</summary>
    /// <param name="id">Name passed to PluginBuilder.Tool.</param>
    /// <returns>True if activated. A missing tool, busy editor, overview mode, invalid input or activation error returns false.</returns>
    /// <remarks>A successful switch clears the selection and draft. Call SetMode(Tool.Select) to leave the tool.</remarks>
    public bool ActivateTool(string id)
    {
        if (IsBusy || Camera.Overview || plugins.Tool(id) == null || !ApplyPendingEdits())
            return false;
        ResetTool(Tool.Select, id);
        return ActiveTool == id;
    }

    void DeactivateTool()
    {
        if (activeTool is not { } entry)
            return;
        activeTool = null;
        ActiveTool = null;
        try
        {
            entry.Tool.Deactivate(this);
        }
        catch (Exception ex)
        {
            entry.Owner.Fail(ex);
        }
    }

    void InvokeTool(Action<IEditorTool> run)
    {
        if (activeTool is not { } entry)
            return;
        try
        {
            run(entry.Tool);
        }
        catch (Exception ex)
        {
            entry.Owner.Fail(ex);
            DeactivateTool();
        }
    }

    internal void RouteInput(RoutedEventArgs args)
    {
        if (activeTool != null && args.Source is not TextBox)
        {
            if (args is KeyEventArgs { Key: Avalonia.Input.Key.Escape })
            {
                args.Handled = true;
                InvokeTool(tool => tool.Cancel(this));
                ResetTool(Tool.Select);
                return;
            }
            InvokeTool(tool => tool.Input(this, args));
        }
        if (!args.Handled)
            plugins.Input(this, args);
    }
}
