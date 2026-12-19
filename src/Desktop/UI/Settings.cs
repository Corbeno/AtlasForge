using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    /// <summary>Page names shown in the settings sidebar.</summary>
    internal readonly ListBox sections = new() { Background = Base };

    internal readonly Dictionary<string, int> pageIndices = new();

    /// <summary>Keep Escape available in Settings when no plugin manages the close key.</summary>
    public bool UseDefaultSettingsEscape { get; set; } = true;
    Window? openSettings;

    /// <summary>Close the current settings window if it is open.</summary>
    public void CloseSettings() => openSettings?.Close();

    async void ShowSettings(string? pageId = null) => await SettingsDialog(pageId).ShowDialog(this);

    /// <summary>Hosts the shared settings pages. Done offers a restart once for plugin changes made here.</summary>
    internal Window SettingsDialog(string? pageId = null)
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
        sections.SelectedIndex = pageIndices.GetValueOrDefault(pageId ?? "");
        var selection = store.ProviderSelection;
        var initial = store.Entries.ToDictionary(entry => entry.Id, entry => entry.Enabled);
        async void FinishSettings()
        {
            var restart =
                selection != store.ProviderSelection
                || store.Entries.Any(entry =>
                    entry.Enabled != entry.Active && entry.Enabled != initial.GetValueOrDefault(entry.Id)
                );
            dialog.Close();
            if (restart)
                await OfferRestart();
        }
        var done = Btn("Done", FinishSettings, "check", accent: true);
        var footer = Columns("*,Auto", Note("Plugin changes take effect after restart."), done);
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
                if (e.Source is TextBox && new Chord(e.Key, e.KeyModifiers).IsTypingKey)
                    return;
                e.Handled = plugins.Shortcut(this, e, ShortcutScope.Settings);
                if (
                    !e.Handled
                    && UseDefaultSettingsEscape
                    && e.Key == Avalonia.Input.Key.Escape
                    && e.KeyModifiers == KeyModifiers.None
                )
                {
                    e.Handled = true;
                    dialog.Close();
                }
            },
            Avalonia.Interactivity.RoutingStrategies.Tunnel
        );
        openSettings = dialog;
        dialog.Closed += (_, _) =>
        {
            openSettings = null;
            layout.Children.Remove(settings);
        };
        return dialog;
    }

    /// <summary>Builds the pages registered by plugins and adds the built-in plugin manager last.</summary>
    Control BuildSettings()
    {
        var pages = plugins
            .Build(UiSlot.Settings, this)
            .Select(x => (x.Item.PageId, Name: x.Item.Title, Icon: x.Item.Icon!, Content: x.Content))
            .Append((PageId: "plugins", Name: "Plugins", Icon: (UiIcon)"layers", Content: PluginSettings()));
        var panel = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var views = new List<Control>();
        foreach (var page in pages)
        {
            pageIndices[page.PageId] = views.Count;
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
}
