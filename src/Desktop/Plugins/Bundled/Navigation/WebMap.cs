using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using static AtlasForge.Ui;

namespace AtlasForge;

internal sealed record WebMap(string Name, string Url)
{
    internal static readonly WebMap[] Sites =
    [
        new("OpenStreetMap", "https://www.openstreetmap.org/"),
        new("Rapid editor", "https://rapideditor.org/edit"),
        new("iD editor", "https://www.openstreetmap.org/edit?editor=id"),
    ];

    internal Uri Location(Camera camera)
    {
        var view = MapView.From(camera);
        return new(
            FormattableString.Invariant($"{Url}#map={view.Zoom:0.##}/{view.Latitude:F7}/{view.Longitude:F7}")
        );
    }

    internal static Button Menu(Editor editor)
    {
        var button = Btn("Open in", null, tip: "Open this area in your browser", flat: true);
        var chevron = Icon("chevron", Theme.Muted, 14);
        ((StackPanel)button.Content!).Children.Add(chevron);
        var padding = button.Padding;
        editor.SizeChanged += (_, args) =>
        {
            chevron.IsVisible = args.NewSize.Width >= 1100;
            button.Padding = chevron.IsVisible ? padding : new(3, padding.Top);
        };
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var site in Sites)
        {
            var item = new MenuItem { Header = site.Name };
            item.Click += async (_, _) => await Open(editor, site.Name, site.Location(editor.Camera));
            menu.Items.Add(item);
        }
        button.Flyout = menu;
        return button;
    }

    internal static Uri? FeatureLink(Key? key) =>
        key is { Id: > 0, Type: Kind.Node or Kind.Way } k
            ? new Uri($"https://www.openstreetmap.org/{k.Type.ToString().ToLowerInvariant()}/{k.Id}")
            : null;

    internal static void RegisterFeatureLink(PluginBuilder plugin)
    {
        Button? button = null;
        void Update(Editor editor)
        {
            if (button != null)
                button.IsVisible = editor.Selection.Count == 1 && FeatureLink(editor.Selected) != null;
        }
        plugin.Add(
            "navigation.open-feature",
            UiSlot.InspectorActions,
            editor =>
            {
                button = Btn(
                    "Open in OSM",
                    () =>
                    {
                        if (FeatureLink(editor.Selected) is { } location)
                            _ = Open(editor, "OpenStreetMap", location);
                    },
                    tip: "Open this feature on OpenStreetMap in your browser",
                    flat: true
                );
                button.Padding = new(9, 4);
                button.Margin = new(8, 0, 0, 0);
                DockPanel.SetDock(button, Dock.Right);
                Update(editor);
                return button;
            },
            10
        );
        plugin.On(EditorEvent.SelectionChanged, Update);
    }

    static async Task Open(Editor editor, string name, Uri location)
    {
        try
        {
            if (await editor.Launcher.LaunchUriAsync(location))
                return;
        }
        catch (Exception ex)
        {
            PluginHost.Log($"Could not launch browser for {name}. {ex.Message}");
        }
        await editor.Alert($"Could not open {name}", $"Open this link in your browser:\n\n{location}");
    }
}
