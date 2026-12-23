using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    ModeSession? modeSession;
    bool switchingMode;
    readonly WrapPanel modeButtons = new();
    HashSet<string> favorites = [];

    /// <summary>Available plugin tasks. Standard editing uses a null mode.</summary>
    public IEnumerable<EditorMode> Modes => plugins.Modes.Select(m => m.Mode);

    /// <summary>Current task. Consumers can test Behavior for an interface they support.</summary>
    public EditorMode? ActiveMode { get; private set; }

    internal IDisposable InstallModeCommand(
        PluginBuilder plugin,
        string id,
        Action<Editor> run,
        Shortcut? shortcut
    ) => Register(plugin, owner => plugins.ModeCommand(owner, id, run, shortcut));

    /// <summary>Switch tasks, or pass null for Standard. Pending operations can veto the switch.</summary>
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
        favorites = Preferences.Get("editor.favoriteModes", Array.Empty<string>()).ToHashSet();
        RefreshModes();
    }

    void RefreshModes()
    {
        modeButtons.Children.Clear();
        var select = Btn(
            ActiveMode?.Name ?? "Standard",
            null,
            ActiveMode?.Icon ?? "layers",
            "Choose mode",
            flat: true
        );
        ((StackPanel)select.Content!).Children.Add(Icon("chevron", Palette.Muted, 14));
        var menu = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterClasses = { "atlas-menu" },
        };
        select.Flyout = menu;
        select.MaxWidth = 225;
        modeButtons.Children.Add(select);
        var available = Modes.ToArray();
        foreach (var mode in available.Where(m => favorites.Contains(m.Id)))
        {
            var quick = Btn("", () => Switch(mode.Id), mode.Icon, mode.Name, flat: true);
            if (ActiveMode == mode)
                quick.Background = Palette.ActiveTool;
            modeButtons.Children.Add(quick);
        }
        void Switch(string? id)
        {
            menu.Hide();
            if (!ActivateMode(id))
                _ = Alert(
                    "Cannot switch mode",
                    "Finish or cancel the current operation and check pending edits."
                );
        }
        var search = Field("Search modes");
        var results = Col(2);
        void Option(EditorMode? mode)
        {
            var selected = mode == ActiveMode;
            var ink = selected ? Palette.Mint : Palette.Text;
            var label = T(mode?.Name ?? "Standard", color: ink, bold: true);
            label.Margin = new(9, 0);
            var choose = Btn("", () => Switch(mode?.Id), tip: mode?.Description, flat: true);
            choose.HorizontalAlignment = HorizontalAlignment.Stretch;
            choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            choose.Content = Columns(
                "Auto,*,Auto",
                Icon(mode?.Icon ?? "layers", ink),
                label,
                selected ? Icon("check", ink, 15) : new Border()
            );
            Control favorite = new Border();
            if (mode != null)
            {
                var liked = favorites.Contains(mode.Id);
                var like = Btn(
                    "",
                    () =>
                    {
                        if (!favorites.Remove(mode.Id))
                            favorites.Add(mode.Id);
                        SetPreference("editor.favoriteModes", favorites.ToArray());
                        menu.Hide();
                        RefreshModes();
                    },
                    tip: liked ? "Remove favorite" : "Add favorite",
                    flat: true
                );
                like.Content = T(liked ? "♥" : "♡", 19, liked ? Palette.Mint : Palette.Muted);
                like.HorizontalAlignment = HorizontalAlignment.Stretch;
                favorite = like;
            }
            results.Children.Add(
                new Border
                {
                    Background = selected ? Palette.ActiveTool : null,
                    CornerRadius = new(6),
                    Child = Columns("*,36", choose, favorite),
                }
            );
        }
        void Filter()
        {
            results.Children.Clear();
            var query = search.Text?.Trim() ?? "";
            if ("Standard".Contains(query, StringComparison.OrdinalIgnoreCase))
                Option(null);
            foreach (
                var mode in available.Where(m =>
                    (m.Name + " " + m.Description).Contains(query, StringComparison.OrdinalIgnoreCase)
                )
            )
                Option(mode);
            if (results.Children.Count == 0)
                results.Children.Add(Note("No matching modes"));
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        var heading = Section("Mode");
        heading.Margin = new(8, 3, 0, 0);
        menu.Content = Col(
            7,
            available.Length > 5 ? search : heading,
            new ScrollViewer
            {
                Content = results,
                MaxHeight = 360,
                Width = 236,
            }
        );
    }
}
