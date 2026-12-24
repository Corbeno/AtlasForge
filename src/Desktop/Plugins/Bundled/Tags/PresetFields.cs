using Avalonia.Controls;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

// The raw tag form can load even if Presets.dll is missing. Only this adapter references its types.
internal sealed record SuggestedField(
    string Key,
    string Label,
    string Hint,
    bool Suggested,
    Func<TextBox, Control> Build,
    string Title
);

internal interface IFieldSource : IDisposable
{
    void BindPicker(Control anchor);
    bool Ready { get; }
    (string Id, string Name)? Match(string geometry, Tags tags);
    Dictionary<string, SuggestedField> Fields(string geometry, Tags tags);
    void Choose(Button button, SuggestedField[] options, Action<SuggestedField> select);
}

internal sealed class PresetFields : IFieldSource
{
    readonly IPresetSource source;
    readonly Shortcut? choose;
    readonly Action refresh;

    public PresetFields(Editor editor, Action refresh)
    {
        choose = editor.GetShortcut("Choose");
        source = editor.RequireService<IPresetSource>("presets");
        this.refresh = refresh;
        source.Changed += Changed;
    }

    void Changed(PresetCatalog catalog) => refresh();

    public void Dispose() => source.Changed -= Changed;

    public void BindPicker(Control anchor)
    {
        anchor.AttachedToVisualTree += (_, _) => source.PickerAnchor = anchor;
        anchor.DetachedFromVisualTree += (_, _) =>
        {
            if (source.PickerAnchor == anchor)
                source.PickerAnchor = null;
        };
    }

    public bool Ready => source.Catalog != null;

    public (string Id, string Name)? Match(string geometry, Tags tags) =>
        source.Catalog?.Match(geometry, tags) is { } preset ? (preset.Id, preset.Name) : null;

    public Dictionary<string, SuggestedField> Fields(string geometry, Tags tags)
    {
        var catalog = source.Catalog;
        var preset = catalog?.Match(geometry, tags);
        var available = new Dictionary<string, FormField>();
        if (catalog != null)
        {
            if (preset != null)
                foreach (var row in FormField.For(catalog, preset, geometry, tags))
                    available.TryAdd(row.Key, row);
            foreach (
                string id in new[]
                {
                    "building",
                    "opening_hours",
                    "phone",
                    "website",
                    "email",
                    "operator",
                    "description",
                }
            )
                if (
                    catalog.Fields.TryGetValue(id, out var field)
                    && field.Supports(geometry)
                    && field.Key != ""
                )
                    available.TryAdd(field.Key, new(field, field.Key, field.Label, true, false));
        }

        return available.ToDictionary(
            k => k.Key,
            k =>
            {
                var row = k.Value;
                return new SuggestedField(
                    row.Key,
                    row.Label,
                    row.Field.Hint,
                    !row.Extra && row.Field.Eligible(tags) && row.Field.Region == "",
                    input => FieldControls.WithOptions(choose, row, input),
                    row.ToString()
                );
            }
        );
    }

    public void Choose(Button button, SuggestedField[] options, Action<SuggestedField> select) =>
        FieldControls.Choose(choose, button, options, row => row.Title, select);
}
