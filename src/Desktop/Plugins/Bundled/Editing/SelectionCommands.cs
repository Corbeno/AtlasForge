namespace AtlasForge;

/// <summary>Selection state and interactions provided by the Editing plugin.</summary>
public interface ISelectionEditor
{
    /// <summary>True when the selection tool accepts commands, even if nothing is selected.</summary>
    bool CanEdit { get; }

    /// <summary>Current editable selection or menu target, or null when unavailable or empty.</summary>
    MenuSelection? Current { get; }

    /// <summary>Temporarily replace the selection count with a message.</summary>
    void Feedback(string message);

    /// <summary>Activate a tool to take over a drag of the selected geometry.</summary>
    event Action<Editor> SelectionDrag;

    /// <summary>Prepare a temporary motion preview. Dispose it when the interaction ends.</summary>
    Motion BeginMotion(Feature[] nodes);
}

public sealed partial class EditingPlugin : ISelectionEditor
{
    bool ISelectionEditor.CanEdit => CanEditSelection;

    bool CanEditSelection =>
        OwnsTool
        && editor.ActiveTool == Drawing.Select
        && !editor.Camera.Overview
        && Drag == null
        && !boxing
        && !editor.IsBusy;

    MenuSelection? ISelectionEditor.Current => CanEditSelection && editor.Selected != null ? Menu : null;

    readonly Avalonia.Controls.TextBlock selectionStatus = Ui.T(
        "0 selected",
        UiMetrics.SmallFont,
        Theme.Mint,
        true
    );
    long feedbackUntil;

    void ISelectionEditor.Feedback(string message)
    {
        selectionStatus.Text = message;
        feedbackUntil = Environment.TickCount64 + 3000;
    }

    void SelectionStatus(PluginBuilder p)
    {
        p.Service<ISelectionEditor>(this);
        p.Add("editing.selected", UiSlot.Status, _ => selectionStatus, 5);
        void Refresh(Editor e)
        {
            feedbackUntil = 0;
            selectionStatus.Text = $"{e.Selection.Count:N0} selected";
        }
        p.On(EditorEvent.SelectionChanged, Refresh);
        p.On(EditorEvent.Tick, e =>
        {
            if (feedbackUntil != 0 && Environment.TickCount64 >= feedbackUntil)
                Refresh(e);
        });
    }
}

/// <summary>Register commands that operate on Editing's active selection and commit one undo step.</summary>
/// <param name="plugin">The plugin that owns the commands and their shortcuts.</param>
/// <param name="create">Construct a fresh edit for a command invocation, never during menu layout.</param>
public sealed class SelectionCommands<T>(PluginBuilder plugin, Func<MenuSelection, T> create)
    where T : SelectionEdit
{
    /// <summary>Check eligibility when opening the menu and again before executing. Confirmation follows staging.</summary>
    public void Add(
        Shortcut shortcut,
        int order,
        Func<MenuSelection, bool> available,
        Action<T> stage,
        string group = "Geometry",
        string section = "",
        UiIcon? icon = null,
        Func<Editor, int?>? promote = null,
        Func<T, string>? confirm = null,
        string? unchanged = null,
        UiIcon? groupIcon = null
    ) =>
        AddAsync(
            shortcut,
            order,
            available,
            (edit, _) =>
            {
                stage(edit);
                return Task.CompletedTask;
            },
            group,
            section,
            icon,
            promote,
            confirm,
            unchanged,
            groupIcon
        );

    /// <summary>Stage asynchronously. Stale results are discarded when selection or document changes.</summary>
    public void AddAsync(
        Shortcut shortcut,
        int order,
        Func<MenuSelection, bool> available,
        Func<T, CancellationToken, Task> stage,
        string group = "Geometry",
        string section = "",
        UiIcon? icon = null,
        Func<Editor, int?>? promote = null,
        Func<T, string>? confirm = null,
        string? unchanged = null,
        UiIcon? groupIcon = null
    )
    {
        plugin.CommandAsync(shortcut, async (e, token) =>
        {
            var service = e.RequireService<ISelectionEditor>("editing");
            if (
                service.Current == null
                || !e.ApplyPendingEdits()
                || service.Current is not { } selected
                || !available(selected)
            )
                return;
            var mode = e.ActiveMode;
            bool Current() =>
                !token.IsCancellationRequested
                && e.Doc == selected.Document
                && e.Doc.Revision == selected.Revision
                && e.Selection == selected.Keys
                && mode == e.ActiveMode
                && service.Current != null
                && !e.HasPendingEdits;
            try
            {
                var edit = create(selected);
                await stage(edit, token);
                if (!Current())
                    return;
                if (!edit.HasChanges)
                {
                    if (unchanged != null)
                        service.Feedback(unchanged);
                    return;
                }
                if (confirm != null && (!await e.Ask(shortcut.Name, confirm(edit), "Apply") || !Current()))
                    return;
                edit.Apply(plugin.Id);
                e.RefreshDocument();
                e.SelectMany(edit.Focus);
            }
            catch (InvalidOperationException ex)
            {
                await e.Alert(shortcut.Name, ex.Message);
            }
        });
        plugin.FeatureMenu(
            shortcut.Id,
            shortcut.Name,
            e =>
                e.RequireService<ISelectionEditor>("editing").Current is { } selection
                && available(selection),
            order,
            group,
            icon,
            section,
            groupIcon ?? "area",
            promote: promote
        );
    }
}
