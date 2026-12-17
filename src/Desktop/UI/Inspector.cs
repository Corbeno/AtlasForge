namespace AtlasForge;

partial class Editor
{
    /// <summary>Rebuilds inspector controls for the selected feature. Apply pending edits first to keep them.</summary>
    public void RefreshInspector()
    {
        plugins.Notify(EditorEvent.InspectorClearing, this);
        inspector.Children.Clear();
        UpdateInspectorVisibility();
        if (Selected is not { } key || Doc.Find(key) == null)
            return;

        plugins.Populate(UiSlot.Inspector, inspector, this);
    }
}
