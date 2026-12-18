using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace AtlasForge;

partial class Editor
{
    internal ContextMenu? featureMenu;

    /// <summary>Show the available commands for Selection at the map pointer.</summary>
    public void OpenFeatureMenu()
    {
        if (Camera.Overview || Mode != Tool.Select || Selected == null || !ApplyPendingEdits())
            return;
        featureMenu?.Close();
        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        var groups = new Dictionary<string, MenuItem>();
        var position = Mouse;
        var selection = Selection;
        var document = Doc;
        foreach (var (id, item, keys) in plugins.FeatureMenu(this))
        {
            ItemsControl target = menu;
            if (item.Group.Length > 0)
            {
                if (!groups.TryGetValue(item.Group, out var group))
                {
                    group = new MenuItem { Header = item.Group };
                    groups.Add(item.Group, group);
                    menu.Items.Add(group);
                }
                target = group;
            }
            var header = Ui.Columns(
                "*,Auto",
                Ui.T(item.Label),
                Ui.T(keys, UiMetrics.SmallFont, AtlasForge.Theme.Mint, true)
            );
            header.MinWidth = 270;
            header.ColumnSpacing = 20;
            var action = new MenuItem { Header = header, Tag = id };
            action.Click += (_, _) =>
            {
                if (Doc != document || Selection != selection || Camera.Overview || Mode != Tool.Select)
                    return;
                menu.Close();
                Mouse = position;
                Surface.Focus();
                Run(id);
            };
            target.Items.Add(action);
        }
        if (menu.Items.Count == 0)
            return;
        featureMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (featureMenu == menu)
                featureMenu = null;
        };
        menu.Open(overlay);
    }
}
