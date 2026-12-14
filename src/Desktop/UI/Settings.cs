using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    readonly ListBox sections = new() { Background = Base };
    int keybindsIndex;

    async void ShowSettings(bool keybinds = false) => await SettingsDialog(keybinds).ShowDialog(this);

    Window SettingsDialog(bool keybinds)
    {
        var dialog = new Window
        {
            Title = "AtlasForge Settings",
            Width = 800,
            Height = Math.Min(600, ClientSize.Height - 64),
            MinWidth = 660,
            MinHeight = 410,
            Background = Palette.Panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        sections.SelectedIndex = keybinds ? keybindsIndex : 0;
        var done = Btn("Done", dialog.Close, "check", accent: true);
        var footer = Columns("*,Auto", Note("Changes take effect immediately."), done);
        footer.Margin = new(20, 12);
        var layout = new Grid { RowDefinitions = new("*,1,Auto") };
        var divider = new Border { Background = Edge };
        Grid.SetRow(divider, 1);
        Grid.SetRow(footer, 2);
        layout.Children.Add(settings);
        layout.Children.Add(divider);
        layout.Children.Add(footer);
        dialog.Content = layout;
        dialog.AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (Keybinds.CloseSettings.Matches(e))
                {
                    e.Handled = true;
                    dialog.Close();
                }
            },
            Avalonia.Interactivity.RoutingStrategies.Tunnel
        );
        dialog.Closed += (_, _) => layout.Children.Remove(settings);
        return dialog;
    }

    Control BuildSettings()
    {
        var labels = Check("Labels", overlay.Names, v =>
        {
            overlay.Names = v;
            overlay.InvalidateVisual();
        });
        var nodes = Check("Nodes", Map.Nodes, v =>
        {
            Map.Nodes = v;
            Map.RequestNextFrameRendering();
        });
        var display = Col(
            12,
            Section("Map display"),
            labels,
            nodes,
            Note(
                $"Untagged vertices appear from zoom {RenderMetrics.VertexZoom}. White vertices belong to one way, gray vertices are shared, and rings mark tagged nodes."
            ),
            Rule(),
            Section("Drawing"),
            Check("Snap to existing nodes", snap, v => snap = v),
            Note($"Hold {Keybinds.BypassSnap} while drawing to temporarily bypass snapping.")
        );
        var photos = Col(
            14,
            Section("Esri World Imagery"),
            Note(
                $"Show satellite imagery beneath editable features from zoom {Camera.EditingZoom}. Enabling this sends visible tile coordinates to Esri, including for local files."
            ),
            ImageryControls()
        );
        var presets = Col(
            14,
            Section("Tagging data"),
            Note(
                "Check for updates to the iD tagging schema and Name Suggestion Index. AtlasForge checks the npm registry only when requested."
            ),
            Columns("*,Auto", schemaVersion, schemaButton)
        );

        var pages = new (string Name, string Icon, Control Content)[]
        {
            ("Display & editing", "settings", display),
            ("Imagery", "layers", photos),
            ("Presets", "tag", presets),
            ("Keybinds", "help", ShortcutList()),
        };
        var panel = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var views = new List<Control>();
        foreach (var page in pages)
        {
            if (page.Name == "Keybinds")
                keybindsIndex = views.Count;
            sections.Items.Add(Row(10, Icon(page.Icon, Mint), T(page.Name, bold: true)));
            var content = Col(17, T(page.Name, 20, Palette.Text, true), Rule(), page.Content);
            content.Margin = new(24);
            views.Add(content);
        }
        sections.SelectionChanged += (_, _) =>
        {
            if (sections.SelectedIndex < 0)
                return;
            panel.Content = views[sections.SelectedIndex];
            panel.Offset = default;
        };
        var navigation = new Border
        {
            Background = Base,
            Padding = new(8, 16),
            Child = sections,
        };
        return Columns("202,*", navigation, panel);
    }

    Control ShortcutList()
    {
        var list = Col(9);
        void Entry(string name, string keys) =>
            list.Children.Add(Columns("*,Auto", T(name), T(keys, UiMetrics.SmallFont, Mint, true)));
        list.Children.Add(KeyboardControls());
        list.Children.Add(Section("Mouse"));
        Entry("Pan in any tool", "Right or middle drag");
        Entry("Zoom at pointer", "Scroll");
        Entry("Insert a vertex", "Double-click edge");
        Entry("Pick way through node", $"{Keybinds.PickWay} + click");
        Entry("Finish drawing", "Double-click");
        Entry("Bypass snapping", $"{Keybinds.BypassSnap} + click");
        Entry("Align imagery", $"{Keybinds.Align} + left drag");
        Entry("Zoom in overview", "Double-click");
        Entry("Edit at pointer in overview", $"{Keybinds.JumpToEdit} + double-click");
        return list;
    }
}
