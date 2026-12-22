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
            item.Click += async (_, _) => await site.Open(editor);
            menu.Items.Add(item);
        }
        button.Flyout = menu;
        return button;
    }

    async Task Open(Editor editor)
    {
        var location = Location(editor.Camera);
        try
        {
            if (await editor.Launcher.LaunchUriAsync(location))
                return;
        }
        catch (Exception ex)
        {
            PluginHost.Log($"Could not launch browser for {Name}. {ex.Message}");
        }
        await editor.Alert($"Could not open {Name}", $"Open this link in your browser:\n\n{location}");
    }
}
