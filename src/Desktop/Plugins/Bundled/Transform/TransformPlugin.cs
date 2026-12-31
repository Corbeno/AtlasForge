using Avalonia.Controls;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Move, rotate and resize complete selections.</summary>
public sealed class TransformPlugin : IAtlasPlugin
{
    readonly TransformKeys bindings = new();
    readonly TransformTool tool = new();
    ISelectionEditor? selection;
    Editor editor = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.Tool(TransformTool.Move, tool, options: new(PreserveSelection: true));
        p.Tool(TransformTool.Rotate, tool, options: new(PreserveSelection: true));
        p.Gesture("Move selection", "Drag selected edge or area");
        p.Add("transform.hint", UiSlot.Map, Hint);
        p.On(EditorEvent.Ready, e =>
        {
            editor = e;
            selection = e.RequireService<ISelectionEditor>("editing");
            selection.SelectionDrag += StartDrag;
        });
        p.On(EditorEvent.Closed, _ =>
        {
            if (selection != null)
                selection.SelectionDrag -= StartDrag;
        });
        p.OnDocumentChanged(
            (e, change) =>
            {
                if (change.Kind != ChangeKind.Merge)
                    tool.CancelIfActive(e);
            }
        );
        p.On(EditorEvent.SelectionChanged, tool.CancelIfActive);
        p.On(EditorEvent.ViewChanged, tool.Update);

        static bool Multiple(MenuSelection s) => s.Objects && (!s.Single || s.Ways > 0);
        Gesture(bindings.Move, TransformTool.Move, 50, "Move", "move-window");
        Gesture(bindings.Rotate, TransformTool.Rotate, 51, "Rotate");

        var commands = new SelectionCommands<TransformEdit>(p, s => new(s));
        commands.Add(
            bindings.ReflectLong,
            52,
            Multiple,
            edit => edit.Reflect(true),
            "Transform",
            groupIcon: "move-window"
        );
        commands.Add(
            bindings.ReflectShort,
            53,
            Multiple,
            edit => edit.Reflect(false),
            "Transform",
            groupIcon: "move-window"
        );
        foreach (var (key, pixels) in TransformKeys.Nudges())
            commands.Add(
                key,
                54,
                s => s.Objects,
                edit => edit.Translate(pixels / editor.Camera.Scale),
                "Transform/Nudge",
                groupIcon: "move-window"
            );
        foreach (var (key, factor) in TransformKeys.ScaleFactors())
            commands.Add(
                key,
                55,
                Multiple,
                edit => edit.Scale(factor),
                "Transform/Scale",
                groupIcon: "move-window"
            );

        void Gesture(Shortcut shortcut, string mode, int order, string label, UiIcon? icon = null)
        {
            bool Available(MenuSelection s) => mode == TransformTool.Move ? s.Objects : Multiple(s);
            p.FeatureMenu(
                shortcut.Id,
                label,
                _ => selection?.Current is { } current && Available(current),
                order,
                "Transform",
                icon,
                groupIcon: "move-window"
            );
            p.Command(shortcut, e =>
            {
                if (
                    selection?.Current != null
                    && e.ApplyPendingEdits()
                    && selection.Current is { } current
                    && Available(current)
                )
                    tool.Start(e, current, mode);
            });
        }
    }

    void StartDrag(Editor editor)
    {
        if (selection?.Current is { Objects: true } current)
            tool.Start(editor, current, TransformTool.Move, drag: true);
    }

    Control Hint(Editor editor)
    {
        var label = T("", UiMetrics.SmallFont, Theme.Text, true);
        var finish = editor.GetShortcut("Finish") is { } shortcut
            ? editor.CommandButton("Finish", "check", shortcut, true)
            : Btn("Finish", tool.Commit, "check", accent: true);
        var hint = Drawing.Hint(editor, label, finish);
        tool.ShowHint = action =>
        {
            hint.IsVisible = action != null;
            label.Text =
                action == null
                    ? ""
                    : (action == TransformTool.Rotate ? bindings.Rotate : bindings.Move).Name
                        + " · Click to apply";
        };
        return hint;
    }
}
