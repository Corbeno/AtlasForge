using Avalonia.Input;

namespace AtlasForge;

/// <summary>Search loaded objects or find places worldwide and fit the selected result to the map.</summary>
public sealed class SearchPlugin : IAtlasPlugin
{
    readonly List<Place> recent = [];
    PlaceLookup? lookup;

    /// <inheritdoc/>
    public void Configure(PluginBuilder plugin)
    {
        var icon = plugin.Icon("search.lens", GetType().Assembly, "AtlasForge.Icons.search.svg");
        var watch = new SearchWatch();
        watch.Configure(plugin);
        var local = new Shortcut(
            "search.local",
            "Map",
            "Search local data",
            ShortcutScope.Map,
            [new(Avalonia.Input.Key.F, KeyModifiers.Control)]
        );
        plugin.Add(
            "search.local.button",
            UiSlot.ViewMenu,
            e => e.CommandButton("Search local data", icon, local),
            35
        );
        plugin.CommandAsync(local, async (editor, token) =>
        {
            var dialog = new LocalSearchDialog(editor, token, watch);
            await dialog.ShowDialog(editor);
            if (!token.IsCancellationRequested)
                editor.Surface.Focus();
        });
        var open = new Shortcut(
            "search.open",
            "Map",
            "Search OpenStreetMap",
            ShortcutScope.Editor,
            [new(Avalonia.Input.Key.F, KeyModifiers.Control | KeyModifiers.Shift)]
        );
        plugin.Add(
            "search.button",
            UiSlot.HeaderLeft,
            e => e.CommandButton("Search", icon, open, flat: true),
            25
        );
        plugin.CommandAsync(open, async (editor, token) =>
        {
            var dialog = new SearchDialog(
                (query, cancellation) => (lookup ??= new()).Search(query, editor.Camera, cancellation),
                recent,
                token
            );
            var place = await dialog.ShowDialog<Place?>(editor);
            if (token.IsCancellationRequested)
                return;
            if (place != null)
            {
                recent.Remove(place);
                recent.Insert(0, place);
                if (recent.Count > 6)
                    recent.RemoveAt(6);
                editor.IsLocal = false;
                editor.Hover = null;
                place.Fit(editor.Camera);
                editor.View();
            }
            editor.Surface.Focus();
        });
        plugin.On(EditorEvent.Closed, _ => lookup?.Dispose());
    }
}
