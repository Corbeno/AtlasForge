using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Adds tag editing to the inspector and a shortcut to discard pending changes.</summary>
public sealed class TagsPlugin : IAtlasPlugin, IEditBuffer
{
    readonly TagsKeys bindings = new();

    Editor editor = null!;
    IFieldSource? presets;

    string pluginId = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        pluginId = p.Id;
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            if (e.HasDependency(pluginId, "presets"))
                presets = new PresetFields(e, () => tagForm?.RefreshFields());
        });
        p.On(EditorEvent.Closed, _ => presets?.Dispose());
        void Clear(Editor _)
        {
            tagForm = null;
            multiple = null;
        }
        p.On(EditorEvent.DocumentReplaced, Clear);
        p.On(EditorEvent.InspectorClearing, Clear);
        var paste = new Shortcut(
            "tags.paste",
            "Tags",
            "Paste tags",
            ShortcutScope.Editing,
            [new(Avalonia.Input.Key.V, KeyModifiers.Control | KeyModifiers.Shift)]
        );
        p.CommandAsync(paste, PasteTags);
        p.FeatureMenu(
            paste.Id,
            paste.Name,
            e => e.Selection.Count > 0,
            44,
            "Clipboard",
            section: "tags",
            groupIcon: "copy"
        );
        p.CommandAsync("tags.copy", async (e, _) =>
        {
            if (e.Selected is { } key && e.Doc.Find(key) is { } f && e.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(TagText.Format(f.Tags));
        });
        p.FeatureMenu(
            "tags.copy",
            "Copy tags",
            e => e.Selection.Count == 1 && e.Selected is { } key && e.Doc.Find(key)?.Tags.Count > 0,
            43,
            "Clipboard",
            section: "tags",
            groupIcon: "copy"
        );
        p.RegisterShortcut(bindings.TagEnter);
        p.Command(bindings.Discard, e =>
        {
            e.RefreshInspector();
            e.Surface.Focus();
        });
        p.Inspector(
            "tags",
            "OpenStreetMap feature",
            e => e.Selection.Count == 1 && e.Selected is { } key && e.Doc.Find(key) != null,
            _ => TagInspector(),
            10
        );
        p.Inspector(
            "tags.multiple",
            "Edit features",
            e => e.Selection.Count > 1,
            e => multiple = new MultiTagForm(e, pluginId, bindings.TagEnter),
            10
        );
    }

    async Task PasteTags(Editor e, CancellationToken token)
    {
        if (e.Selection.Count == 0 || e.Clipboard == null || !e.ApplyPendingEdits())
            return;
        var doc = e.Doc;
        var selection = e.Selection;
        var group = new TagSelection(doc, selection);
        var text = await e.Clipboard.TryGetTextAsync();
        if (token.IsCancellationRequested || selection != e.Selection || doc != e.Doc)
            return;
        var error = TagText.Parse(text ?? "", out var tags);
        if (error != null || tags.Count == 0)
        {
            await e.Alert("Paste tags", error ?? "Copy tags as key=value lines first.");
            return;
        }
        var conflicts = tags
            .Keys.Where(k => group.Features.Any(f => f.Tags.TryGetValue(k, out var v) && v != tags[k]))
            .ToArray();
        if (
            conflicts.Length > 0
            && !await e.Ask(
                "Paste tags",
                $"Replace conflicting values for {string.Join(", ", conflicts)} across {selection.Count} selected objects? Other keys will be kept.",
                "Replace"
            )
        )
            return;
        if (
            token.IsCancellationRequested
            || selection != e.Selection
            || doc != e.Doc
            || !e.ApplyPendingEdits()
        )
            return;
        try
        {
            group.Commit(doc, tags.ToDictionary(pair => pair.Key, pair => (string?)pair.Value), pluginId);
            e.RefreshDocument();
            e.RefreshInspector();
        }
        catch (InvalidOperationException ex)
        {
            await e.Alert("Paste tags", ex.Message);
        }
    }

    /// <summary>Tag editor for the selected feature. Null when no form is open.</summary>
    internal TagForm? tagForm;
    MultiTagForm? multiple;

    /// <summary>True when the form contains changes that have not reached the document.</summary>
    public bool HasPendingEdits => tagForm?.Dirty == true || multiple?.Dirty == true;

    /// <summary>Saves pending tags without moving the caret or rebuilding the form.</summary>
    /// <returns>False if the user must correct a tag error before continuing.</returns>
    public bool ApplyEdits()
    {
        if (multiple is { Dirty: true })
        {
            multiple.RequestDecision();
            return false;
        }
        if (
            tagForm is not { Dirty: true } form
            || editor.Selected is not { } key
            || editor.Doc.Find(key) is not { } feature
        )
            return true;
        if (form.Error != null)
        {
            form.Raw.Focus();
            form.Raw.BringIntoView();
            return false;
        }
        // Keep the active input, caret and scroll position intact while applying a typing pause.
        editor.Doc.Commit(
            [feature with { Tags = new Dictionary<string, string>(form.Draft) }],
            origin: pluginId
        );
        var saved = editor.Doc.Find(key)!;
        form.AcceptChanges(saved, FeatureInfo(saved));
        editor.RefreshDocument();
        return true;
    }

    /// <summary>Builds the tag form and links to ways that use the selected node.</summary>
    Control TagInspector()
    {
        var key = editor.Selected!.Value;
        var feature = editor.Doc.Find(key)!;
        var group = Col(14);
        var usePresets = key.Type != Kind.Relation && presets != null;
        tagForm = new TagForm(
            bindings.TagEnter,
            editor.GetShortcut("Preset"),
            editor.Doc,
            feature,
            usePresets ? presets : null,
            usePresets && editor.HasCommand("Preset") ? () => editor.Run("Preset") : null,
            form =>
            {
                if (form == tagForm)
                    ApplyEdits();
            },
            FeatureInfo(feature)
        );
        group.Children.Add(tagForm);
        if (key.Type != Kind.Node)
            return group;

        var parents = editor.Doc.Users(key).Where(k => k.Type == Kind.Way).ToArray();
        if (parents.Length == 0)
            return group;
        group.Children.Add(Section("Connected ways"));
        foreach (var parent in parents.Take(3))
        {
            var button = Btn(
                editor.Doc.Title(editor.Doc.Find(parent)!),
                () =>
                {
                    if (ApplyEdits())
                        editor.Select(parent);
                },
                "way"
            );
            button.MaxWidth = 272;
            group.Children.Add(button);
        }
        return group;
    }

    /// <summary>Formats the feature ID, version and edit state, plus coordinates or measurements.</summary>
    string FeatureInfo(Feature f)
    {
        var text =
            $"{f.Key}   ·   {(f.Version == 0 ? "New" : $"v{f.Version}")}   ·   {f.Action ?? "Unchanged"}";
        if (f.Key.Type == Kind.Node)
            return text + "\n" + Mercator.Format(f.Position);

        if (!editor.Doc.Index.Shapes.TryGetValue(f.Key, out var shape))
            return text;
        var pts = shape.Points;
        double length = 0;
        double area = 0;
        for (int i = 1; i < pts.Length; i++)
        {
            var a = pts[i - 1] - pts[0];
            var b = pts[i] - pts[0];
            length += (a - b).ToVector().Length;
            area += a.X * b.Y - a.Y * b.X;
        }
        var scale = Mercator.Meters(pts[0]);
        return text
            + $"\n{pts.Length - (f.Closed ? 1 : 0)} vertices   ·   {length * scale:N1} m"
            + (editor.Doc.IsArea(f) ? $"   ·   {Math.Abs(area) * scale * scale / 2:N0} m²" : "");
    }
}
