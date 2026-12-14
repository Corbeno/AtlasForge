using Avalonia.Controls;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

partial class Editor
{
    TagForm? tagForm;
    bool tagDirty => tagForm?.Dirty == true;

    bool ApplyTags()
    {
        if (
            tagForm is not { Dirty: true } form
            || Selected is not { } key
            || Doc.Find(key) is not { } feature
        )
            return true;
        if (form.Error is { } error)
        {
            Status(error);
            form.Raw.Focus();
            form.Raw.BringIntoView();
            return false;
        }
        // Keep the active input, caret and scroll position intact while applying a typing pause.
        Doc.Commit([feature with { Tags = new(form.Draft) }]);
        var saved = Doc.Find(key)!;
        form.AcceptChanges(saved, FeatureInfo(saved));
        Hover = null;
        Map.Rebuild(Doc.Index);
        Counts();
        overlay.InvalidateVisual();
        return true;
    }

    void Inspect()
    {
        tagForm = null;
        inspector.Children.Clear();
        UpdateInspectorVisibility();
        if (Selected is not { } key || Doc.Find(key) is not { } feature)
            return;

        tagForm = new TagForm(
            Doc,
            feature,
            catalog,
            () => OpenPresets(),
            form =>
            {
                if (form == tagForm)
                    ApplyTags();
            },
            FeatureInfo(feature)
        );
        inspector.Children.Add(tagForm);
        if (key.Type != Kind.Node)
            return;

        var parents = Doc.Users(key).Where(k => k.Type == Kind.Way).ToArray();
        if (parents.Length == 0)
            return;
        inspector.Children.Add(Section("Connected ways"));
        foreach (var parent in parents.Take(3))
        {
            var button = Btn(
                Doc.Find(parent)!.Title,
                () =>
                {
                    if (ApplyTags())
                        Select(parent);
                },
                "way"
            );
            button.MaxWidth = 272;
            inspector.Children.Add(button);
        }
    }

    string FeatureInfo(Feature f)
    {
        var text =
            $"{f.Key}   ·   {(f.Version == 0 ? "New" : $"v{f.Version}")}   ·   {f.Action ?? "Unchanged"}";
        if (f.Key.Type == Kind.Node)
            return text + "\n" + Mercator.Format(f.Position);

        if (!Doc.Index.Shapes.TryGetValue(f.Key, out var shape))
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
            + (f.Area ? $"   ·   {Math.Abs(area) * scale * scale / 2:N0} m²" : "");
    }
}
