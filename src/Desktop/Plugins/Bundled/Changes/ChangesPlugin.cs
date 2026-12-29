using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Displays unsaved edits and their geometry.</summary>
public sealed class ChangesPlugin : IAtlasPlugin
{
    TextBlock? label;
    readonly TextBlock heading = T("", 16, Text, true);
    readonly TextBlock message = T("", 12, Muted);
    readonly HashSet<Key> expanded = new();
    readonly AvaloniaList<Change> rows = new();
    readonly ListBox list = new() { Background = Theme.Base, BorderThickness = new(0) };
    const string DockId = "changes.panel";
    readonly Grid panel = new() { RowDefinitions = new("Auto,*,Auto") };
    IVertexDisplay? vertices;
    ChangeOverlay overlay = null!;
    ChangeGeometry? geometry;
    Editor editor = null!;

    string pluginId = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        pluginId = p.Id;
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            overlay = new(e)
            {
                IsHitTestVisible = false,
                IsVisible = false,
                ZIndex = -1,
            };
            vertices = e.GetService<IVertexDisplay>();
            if (vertices != null)
                vertices.Changed += overlay.InvalidateVisual;
            BuildPanel();
        });
        p.Dock(
            DockId,
            "Changes",
            DockSide.Right,
            _ => panel,
            initiallyVisible: false,
            close: _ => TogglePanel()
        );
        p.Add("changes.overlay", UiSlot.Map, _ => overlay);
        p.Add("changes.review", UiSlot.Status, e =>
        {
            label = T("", 12, Mint, true);
            Update(e);
            var button = Btn("", TogglePanel, tip: "Review unsaved map changes");
            button.Content = label;
            button.MinHeight = 0;
            button.Padding = new(9, 1);
            return button;
        });
        p.On(EditorEvent.DocumentChanged, Update);
        p.On(EditorEvent.DocumentSaved, Update);
        p.On(EditorEvent.DocumentReplaced, e =>
        {
            expanded.Clear();
            Update(e);
        });
        p.On(EditorEvent.Closed, _ =>
        {
            if (vertices != null)
                vertices.Changed -= overlay.InvalidateVisual;
        });
        p.On(EditorEvent.SelectionChanged, SyncSelection);
        p.Input((e, _) => overlay.UpdatePointer(e.Hover, e.PendingOperation));
        p.On(EditorEvent.ViewChanged, _ =>
        {
            if (overlay.IsVisible)
                overlay.InvalidateVisual();
        });
    }

    void TogglePanel()
    {
        var show = !editor.IsDockActive(DockId);
        if (show && !editor.ApplyPendingEdits())
            return;
        editor.SetDockVisible(DockId, show);
    }

    void BuildPanel()
    {
        var legend = Row(
            12,
            T("Added", 12, Mint),
            T("Changed", 12, ChangeOverlay.Modified),
            T("Before / deleted", 12, Warn)
        );
        legend.IsVisible = false;
        var toggle = Toggle("Show all changes on map", false, enabled =>
        {
            legend.IsVisible = enabled;
            overlay.ShowAll = enabled;
            overlay.InvalidateVisual();
        });
        var header = Col(5, heading, toggle, legend);
        header.Margin = new(16, 9, 10, 12);
        panel.Children.Add(header);
        list.ItemsSource = rows;
        list.ItemTemplate = new FuncDataTemplate<Change>(
            (change, _) => change == null ? new Border() : ChangeRow(change)
        );
        Grid.SetRow(list, 1);
        panel.Children.Add(list);
        message.Margin = new(16, 12);
        Grid.SetRow(message, 2);
        panel.Children.Add(message);
        panel.AttachedToVisualTree += (_, _) =>
        {
            overlay.IsVisible = true;
            Update(editor);
        };
        panel.DetachedFromVisualTree += (_, _) =>
        {
            overlay.IsVisible = false;
            overlay.Clear();
            geometry = null;
            rows.Clear();
        };
    }

    void Update(Editor e)
    {
        var count = e.Doc.UnsavedChanges.Count;
        if (label != null)
            label.Text = $"Changes ({count:N0})";
        if (count == 0)
            expanded.Clear();
        if (!overlay.IsVisible)
            return;
        heading.Text = $"Unsaved changes ({count:N0})";
        geometry = new(e.Doc);
        var groups = geometry.Groups().ToArray();
        expanded.IntersectWith(groups.Where(c => c.NodeEdits.Length > 0).Select(c => c.Feature.Key));
        rows.Clear();
        rows.AddRange(groups.SelectMany(VisibleRows));
        overlay.Rebuild(geometry);
        SyncSelection(e);
    }

    IEnumerable<Change> VisibleRows(Change group)
    {
        yield return group;
        if (expanded.Contains(group.Feature.Key))
            foreach (var child in group.NodeEdits)
                yield return child;
    }

    void SyncSelection(Editor e)
    {
        if (!overlay.IsVisible)
            return;
        if (list.SelectedItem is not Change selected || selected.Feature.Key != e.Selected)
            list.SelectedItem = e.Selected is { } key
                ? rows.FirstOrDefault(c => c.Feature.Key == key)
                    ?? rows.FirstOrDefault(c => c.NodeEdits.Any(child => child.Feature.Key == key))
                : null;
        message.Text = rows.Count == 0 ? "No unsaved changes" : "Click a change to locate it on the map";
        overlay.InvalidateVisual();
    }

    Control ChangeRow(Change change)
    {
        var tip =
            change.NodeEdits.Length == 0
                ? $"Revert changes to {change.Feature.Key}"
                : $"Revert {change.Feature.Key} and its node edits";
        var revert = Btn("", () => Revert(change), "undo", tip, flat: true);
        var button = Columns("*,36", RowButton(change), revert);
        if (change.NodeEdits.Length == 0)
        {
            if (change.Parent != null)
                button.Margin = new(36, 0, 0, 0);
            return button;
        }

        var key = change.Feature.Key;
        var arrow = Icon("chevron", Mint, 16);
        var toggle = Btn("", null, flat: true);
        toggle.Click += (_, _) => ToggleNodes();
        toggle.Content = arrow;
        UpdateArrow();
        return Columns("36,*", toggle, button);

        void UpdateArrow()
        {
            var open = expanded.Contains(key);
            arrow.RenderTransform = new RotateTransform(open ? 0 : -90);
            ToolTip.SetTip(toggle, open ? "Collapse node edits" : "Expand node edits");
        }

        void ToggleNodes()
        {
            var index = rows.IndexOf(change);
            if (index < 0)
                return;
            if (expanded.Remove(key))
                rows.RemoveRange(index + 1, change.NodeEdits.Length);
            else
            {
                expanded.Add(key);
                rows.InsertRange(index + 1, change.NodeEdits);
            }
            UpdateArrow();
            SyncSelection(editor);
        }
    }

    Button RowButton(Change change)
    {
        var f = change.Feature;
        var name = editor.Doc.Title(f);
        var title = name == f.Key.Type.ToString() ? $"{f.Key}" : $"{f.Key}   ·   {name}";
        var color =
            change.Edit.Before == null ? Mint
            : change.Edit.After == null ? Warn
            : ChangeOverlay.Modified;
        var row = Col(5, Columns("*,Auto", T(title, 13, Text, true), T(change.Action, 12, color, true)));
        var preview = change.Preview();
        var count = change.NodeEdits.Length;
        if (count > 0)
        {
            var summary = count == 1 ? "1 node edit" : $"{count:N0} node edits";
            preview = $"{summary}   ·   {preview}";
        }
        if (preview.Length > 0)
        {
            var tags = T(preview, 12, Muted);
            tags.TextWrapping = TextWrapping.Wrap;
            tags.MaxLines = 3;
            row.Children.Add(tags);
        }
        var button = Btn("", () => Locate(change), flat: true);
        button.Content = row;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(2, 6);
        var details = string.Join(Environment.NewLine, change.Lines());
        if (details.Length > 0)
            ToolTip.SetTip(
                button,
                new TextBlock
                {
                    Text = details,
                    MaxWidth = 500,
                    TextWrapping = TextWrapping.Wrap,
                }
            );
        return button;
    }

    async void Revert(Change change)
    {
        if (editor.IsBusy || !editor.ApplyPendingEdits())
            return;
        if (editor.PendingOperation != null)
        {
            await editor.Alert(
                "Operation in progress",
                "Finish or cancel the operation before reverting edits."
            );
            return;
        }
        try
        {
            change.Revert(editor.Doc, pluginId);
        }
        catch (InvalidOperationException error)
        {
            await editor.Alert("Cannot revert change", error.Message);
            return;
        }
        editor.RefreshDocument();
        editor.SelectMany(editor.Selection.Where(key => editor.Doc.Find(key) != null));
        editor.Surface.Focus();
    }

    void Locate(Change change)
    {
        if (!editor.ApplyPendingEdits() || geometry == null)
            return;
        var points = geometry
            .Paths(change.Feature, change.Edit.After == null)
            .SelectMany(path => path)
            .ToArray();
        if (points.Length == 0)
        {
            message.Text = "No geometry available for this feature";
            return;
        }
        var bounds = Shape.Extent(points);
        var cam = editor.Camera;
        // The overlay covers the unobstructed map. The camera also spans the sidebar.
        var width = Math.Max(1, overlay.Bounds.Width);
        var height = overlay.Bounds.Height;
        var middle = new Rect(width / 3, height / 3, width / 3, height / 3);
        if (cam.Overview || change.Edit.After == null || !middle.Contains(cam.Screen(bounds.Center)))
        {
            var scale = Math.Min(width / Math.Max(1, bounds.Width), height / Math.Max(1, bounds.Height));
            cam.Zoom = Math.Clamp(
                MapDefaults.ReferenceZoom + Math.Log2(scale * 0.75),
                cam.WorldZoom,
                MapDefaults.MaxFitZoom
            );
            cam.Center = bounds.Center + new Point((cam.Size.Width - width) / (2 * cam.Scale), 0);
            editor.View();
        }
        editor.Hover = null;
        var key = change.Feature.Key;
        list.SelectedItem = change;
        editor.Select(editor.Doc.Find(key) != null ? key : null);
        editor.Surface.Focus();
        if (change.Edit.After == null)
            message.Text = $"Last saved location of {key}";
    }
}
