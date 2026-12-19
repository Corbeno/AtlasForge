namespace AtlasForge;

partial class Editor
{
    /// <summary>Rebuilds inspector controls for the selected feature. Apply pending edits first to keep them.</summary>
    public void RefreshInspector()
    {
        plugins.Notify(EditorEvent.InspectorClearing, this);
        inspector.Children.Clear();
        inspectorTitle.Text = "Selection";
        foreach (var (item, control) in plugins.Build(UiSlot.Inspector, this))
        {
            if (inspector.Children.Count == 0 && item.Title.Length > 0)
                inspectorTitle.Text = item.Title;
            inspector.Children.Add(control);
        }
        RefreshPanels();
    }
}
