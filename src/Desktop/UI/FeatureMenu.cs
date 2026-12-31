using Avalonia.Controls;

namespace AtlasForge;

partial class Editor
{
    internal ContextMenu? featureMenu;

    /// <summary>Highlight the menu selection on the map. Dismissing the menu restores the previous selection without changing the inspector.</summary>
    /// <param name="target">Use the current selection if omitted or already selected. Otherwise target this feature alone.</param>
    public void OpenFeatureMenu(Key? target = null) => ShowContextMenu("feature", target);

    /// <summary>Open a named menu at the map pointer. Commands receive the original pointer location. A changed selection, tool, document or mode cancels the click.</summary>
    public void OpenContextMenu(string name) => ShowContextMenu(name, null);

    void ShowContextMenu(string name, Key? targetKey)
    {
        if (
            (name == "feature" && (Camera.Overview || (targetKey ?? Selected) == null))
            || !ApplyPendingEdits()
        )
            return;
        featureMenu?.Close();
        if (targetKey is { } key && Doc.Find(key) == null)
            return;
        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        var groups = new Dictionary<(ItemsControl Parent, string Title), MenuItem>();
        var sections = new Dictionary<ItemsControl, (bool Group, string Section)>();
        void Append(ItemsControl parent, MenuItem row, string section = "", bool submenu = false)
        {
            var next = (submenu, section);
            if (sections.TryGetValue(parent, out var previous) && next != previous)
                parent.Items.Add(new Separator());
            sections[parent] = next;
            parent.Items.Add(row);
        }

        static void SetIcon(MenuItem row, UiIcon? icon, bool destructive = false)
        {
            if (icon == null || row.Icon != null)
                return;
            try
            {
                row.Icon = Ui.Icon(icon, destructive ? AtlasForge.Theme.Warn : null, 16);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"Menu icon {icon.Id}: {ex.Message}");
            }
        }
        var position = Mouse;
        var selection = Selection;
        var lifetime = DocumentLifetime;
        var overview = Camera.Overview;
        var tool = ActiveTool;
        var mode = ActiveMode;
        IReadOnlyList<Key> targets = targetKey is { } hit && !selection.Contains(hit) ? [hit] : selection;
        // Availability callbacks read Selection. Evaluate them synchronously without
        // publishing a selection change or rebuilding the inspector.
        var entries = AvailableEntries();
        (string Id, FeatureAction Item, string Keys)[] AvailableEntries()
        {
            Selection = targets;
            try
            {
                return plugins.FeatureMenu(this, name).ToArray();
            }
            finally
            {
                if (Selection == targets)
                    Selection = selection;
            }
        }
        foreach (var (id, item, keys) in entries)
        {
            ItemsControl target = menu;
            if (item.Group.Length > 0)
            {
                foreach (var title in item.Group.Split('/'))
                {
                    if (!groups.TryGetValue((target, title), out var group))
                    {
                        group = new MenuItem { Header = title };
                        groups.Add((target, title), group);
                        Append(target, group, submenu: true);
                    }
                    if (target == menu)
                        SetIcon(group, item.GroupIcon);
                    target = group;
                }
            }
            Grid Header()
            {
                var header = Ui.Columns(
                    "*,Auto",
                    Ui.T(item.Label),
                    Ui.T(keys, UiMetrics.SmallFont, AtlasForge.Theme.Muted)
                );
                header.MinWidth = target == menu ? 222 : 250;
                header.ColumnSpacing = 20;
                return header;
            }
            // Submenu rows may never be shown. Create their controls on first display.
            var action = new MenuItem { Header = target == menu ? Header() : item.Label, Tag = id };
            // The header includes alternate shortcuts. Use the space Fluent reserves
            // for its own gesture and submenu arrow on these leaf items.
            action.TemplateApplied += (_, args) =>
            {
                if (action.Header is string)
                    action.Header = Header();
                if (args.NameScope.Find<Control>("PART_HeaderPresenter") is { } presenter)
                    Grid.SetColumnSpan(presenter, 3);
            };
            SetIcon(action, item.Icon, item.Destructive);

            action.Click += (_, _) =>
            {
                if (
                    lifetime.IsCancellationRequested
                    || Selection != targets
                    || (targetKey is { } idKey && Doc.Find(idKey) == null)
                    || Camera.Overview != overview
                    || ActiveTool != tool
                    || ActiveMode != mode
                )
                    return;
                menu.Close();
                Mouse = position;
                Surface.Focus();
                if (targets != selection)
                    SelectMany(targets);
                Run(id);
            };
            Append(target, action, item.Section);
        }
        if (menu.Items.Count == 0 || Selection != selection)
            return;
        featureMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (featureMenu != menu)
                return;
            featureMenu = null;
            if (Selection == targets && targets != selection)
            {
                Selection = selection;
                overlay.InvalidateVisual();
            }
        };
        menu.Open(overlay);
        if (menu.IsOpen && targets != selection)
        {
            Selection = targets;
            overlay.InvalidateVisual();
        }
    }
}
