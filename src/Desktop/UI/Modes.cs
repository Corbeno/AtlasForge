using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    ModeSession? modeSession;
    bool switchingMode;
    readonly WrapPanel modeButtons = new();
    HashSet<string?> favorites = [];

    /// <summary>Registered mapping modes. Standard is available separately.</summary>
    public IEnumerable<EditorMode> Modes => plugins.Modes.Select(m => m.Mode);

    /// <summary>The active mapping mode, or null for Standard.</summary>
    public EditorMode? ActiveMode { get; private set; }

    internal IDisposable InstallModeCommand(
        PluginBuilder plugin,
        string id,
        Action<Editor> run,
        Shortcut? shortcut
    ) => Register(plugin, owner => plugins.ModeCommand(owner, id, run, shortcut));

    /// <summary>Switch modes, or pass null for Standard. Pending edits can block the switch.</summary>
    public bool ActivateMode(string? id)
    {
        if (!runtimeReady || switchingMode || IsBusy)
            return false;
        if (id == ActiveMode?.Id)
            return true;
        var next = plugins.Modes.FirstOrDefault(m => m.Mode.Id == id);
        if (id != null && next.Mode == null)
            return false;
        switchingMode = true;
        try
        {
            if (
                activeTool?.Options.DiscardOnModeSwitch != true
                && !CanLeaveTool(next.Mode?.EntryTool ?? plugins.DefaultTool)
            )
                return false;
            if (!ApplyPendingEdits())
                return false;
            DeactivateTool();
            modeSession?.Dispose();
            modeSession = null;
            ActiveMode = next.Mode;
            if (next.Mode != null)
            {
                modeSession = new(this, next.Plugin, plugins);
                try
                {
                    next.Enter(modeSession);
                    if (next.Mode.EntryTool is { } tool && plugins.Tool(tool) == null)
                        throw new InvalidOperationException("Missing mode tool " + tool);
                }
                catch (Exception ex)
                {
                    plugins.Owner(next.Plugin).Fail(ex);
                    modeSession.Dispose();
                    modeSession = null;
                    ActiveMode = null;
                }
            }
            ResetTool(Camera.Overview ? null : ActiveMode?.EntryTool);
            RefreshModes();
            RefreshToolbars();
            overlay.InvalidateVisual();
            plugins.Notify(EditorEvent.ModeChanged, this);
            return ActiveMode?.Id == id;
        }
        finally
        {
            switchingMode = false;
        }
    }

    void BuildModes()
    {
        if (!Modes.Any())
            return;
        favorites = Preferences.Get("editor.favoriteModes", Array.Empty<string?>()).ToHashSet();
        RefreshModes();
    }

    void RefreshModes()
    {
        modeButtons.Children.Clear();
        var available = Modes.Prepend<EditorMode?>(null).ToArray();
        if (available.Length == 1)
            return;

        var select = Btn("", null, tip: "Choose mode", flat: true);
        var name = ActiveMode?.Name ?? "Standard";
        var title = T(name, bold: true);
        title.MaxWidth = 150;
        var chevron = Icon("chevron", Palette.Muted, 14);
        select.Content = Row(7, Icon(ActiveMode?.Icon ?? "layers"), title, chevron);
        AutomationProperties.SetName(select, $"Choose mode, {name}");
        var menu = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterClasses = { "atlas-menu" },
        };
        select.Flyout = menu;
        menu.Opened += (_, _) => select.Background = Palette.ActiveTool;
        menu.Closed += (_, _) => select.Background = Brushes.Transparent;
        var strip = new WrapPanel { Children = { select } };
        modeButtons.Children.Add(Card(strip, Palette.Base, 2, 8));
        RefreshShortcuts();

        void RefreshShortcuts()
        {
            // Keep the flyout anchor attached while a star is toggled.
            strip.Children.RemoveRange(1, strip.Children.Count - 1);
            foreach (var mode in available)
            {
                if (!favorites.Contains(mode?.Id))
                    continue;
                var label = mode?.Name ?? "Standard";
                var quick = Btn("", () => Switch(mode), tip: label, flat: true);
                AutomationProperties.SetName(quick, label);
                var active = mode == ActiveMode;
                quick.Content = Icon(mode?.Icon ?? "layers", active ? Palette.Mint : Palette.Text);
                if (active)
                    quick.Background = Palette.ActiveTool;
                strip.Children.Add(strip.Children.Count == 1 ? Row(0, Rule(vertical: true), quick) : quick);
            }
        }

        void Switch(EditorMode? mode)
        {
            menu.Hide();
            if (!ActivateMode(mode?.Id))
                _ = Alert(
                    "Cannot switch mode",
                    "Finish or cancel the current operation and check pending edits."
                );
        }

        var search = Field("Search modes");
        var results = Col(2);
        void Filter()
        {
            results.Children.Clear();
            var query = search.Text?.Trim() ?? "";
            foreach (var mode in available)
            {
                var label = mode?.Name ?? "Standard";
                if (!(label + " " + mode?.Description).Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;
                var selected = mode == ActiveMode;
                var ink = selected ? Palette.Mint : Palette.Text;
                var text = T(label, color: ink, bold: true);
                text.Margin = new(9, 0);
                var choose = Btn("", () => Switch(mode), tip: mode?.Description, flat: true);
                AutomationProperties.SetName(choose, label);
                choose.HorizontalAlignment = HorizontalAlignment.Stretch;
                choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                choose.Content = Columns(
                    "Auto,*,Auto",
                    Icon(mode?.Icon ?? "layers", ink),
                    text,
                    selected ? Icon("check", ink, 15) : new Border()
                );
                results.Children.Add(
                    new Border
                    {
                        Background = selected ? Palette.ActiveTool : null,
                        CornerRadius = new(6),
                        Child = Columns("*,36", choose, ModeFavorite(mode?.Id, label, RefreshShortcuts)),
                    }
                );
            }
            if (results.Children.Count == 0)
                results.Children.Add(Note("No matching modes"));
        }
        var list = new ScrollViewer
        {
            Content = results,
            MaxHeight = 360,
            Width = 236,
        };
        if (available.Length > 6)
        {
            search.TextChanged += (_, _) => Filter();
            menu.Content = Col(7, search, list);
        }
        else
            menu.Content = list;
        Filter();
    }

    Button ModeFavorite(string? id, string label, Action refresh) =>
        FavoriteButton(label, favorites.Contains(id), Palette.Mint, saved =>
        {
            if (saved)
                favorites.Add(id);
            else
                favorites.Remove(id);
            SetPreference("editor.favoriteModes", favorites.ToArray());
            refresh();
        });
}
