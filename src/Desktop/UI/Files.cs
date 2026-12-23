using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    /// <summary>Shows a confirmation dialog owned by this editor.</summary>
    /// <param name="title">Window title and heading.</param>
    /// <param name="message">What the user needs to know before deciding.</param>
    /// <param name="ok">Label for the action that confirms the choice.</param>
    /// <param name="cancel">Label for the action that leaves the editor unchanged.</param>
    /// <returns>True only when the user confirms.</returns>
    public Task<bool> Ask(string title, string message, string ok = "Discard", string cancel = "Cancel") =>
        ShowPrompt(title, message, ok, cancel);

    /// <summary>Shows a message with a single OK button.</summary>
    /// <param name="title">Window title and heading.</param>
    /// <param name="message">What went wrong and how to proceed.</param>
    public Task Alert(string title, string message) => ShowPrompt(title, message, "OK", null);

    Task<bool> ShowPrompt(string title, string message, string ok, string? cancel)
    {
        var window = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Background = Palette.Panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var buttons = Row(8);
        if (cancel != null)
        {
            var back = Btn(cancel, () => window.Close(false));
            back.IsCancel = true;
            buttons.Children.Add(back);
        }
        buttons.Children.Add(Btn(ok, () => window.Close(true), accent: true));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var body = new ScrollViewer { Content = Note(message), MaxHeight = 320 };
        var content = Col(16, T(title, UiMetrics.TitleFont, Palette.Text, true), body, buttons);
        content.Margin = new(24);
        window.Content = content;
        return window.ShowDialog<bool>(TopLevel.GetTopLevel(settings) as Window ?? this);
    }

    /// <summary>Returns true if there is no pending work or the user agrees to discard it.</summary>
    public async Task<bool> MayDiscard() =>
        !Unsaved
        || await Ask(
            "Discard unsaved edits?",
            "Save your work first to keep it. Unsaved changes and unfinished drawings will be lost."
        );

    /// <summary>Asks before discarding edits and closes the window only after confirmation.</summary>
    async void ConfirmClose()
    {
        if (!await MayDiscard())
            return;
        closing = true;
        Close();
    }

    /// <summary>Replaces the current document without asking to save it. Check Unsaved first.</summary>
    /// <param name="doc">Document to display. Its own undo history becomes active.</param>
    /// <param name="name">Document name to show in the window title.</param>
    /// <param name="download">True to enable live map downloads when the live plugin is active. Use false for local files.</param>
    /// <remarks>DocumentReplaced runs after clearing selection and the previous tool, before activating the default tool.</remarks>
    public void Replace(Document doc, string name, bool download)
    {
        local = !download;
        plugins.WithSource<IDataSource>(s => s.Reset());
        foreach (var layer in Layers)
            layer.Reset();
        Map.Clear();
        DeactivateTool();
        Doc.Changed -= DocumentUpdated;
        plugins.EndLifetime(true);
        Doc = doc;
        BindRules();
        lastDetail = null;
        Selection = [];
        Doc.Changed += DocumentUpdated;
        documentName = name;
        plugins.Notify(EditorEvent.DocumentReplaced, this);
        ResetTool(Camera.Overview ? null : ActiveMode?.EntryTool);
        Map.Rebuild(Doc.Index);
        View();
    }
}
