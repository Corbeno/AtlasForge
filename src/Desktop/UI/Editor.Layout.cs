using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

partial class Editor
{
    Border BuildHeader()
    {
        var logo = Row(8, Icon("brand", Mint, 27), T("AtlasForge", UiMetrics.TitleFont, Palette.Text, true));
        logo.Margin = new(0, 0, 15, 0);
        var left = Row(4, logo);
        plugins.Populate(UiSlot.HeaderLeft, left, this);
        BuildModes();
        var right = Row(6);
        plugins.Populate(UiSlot.HeaderRight, right, this);
        if (
            plugins.Has(UiSlot.ViewMenu)
            || Layers.Count > 0
            || GetServices<IDataSource>().Count > 1
            || GetServices<ITileSource>().Count > 1
        )
        {
            ConfigureViewMenu();
            right.Children.Add(viewButton);
        }
        right.Children.Add(Btn("Settings", () => ShowSettings(), "settings", "Settings", flat: true));
        return new Border
        {
            MinHeight = 60,
            Padding = new(17, 11),
            Background = Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(0, 0, 0, 1),
            Child = Columns("*,Auto", new WrapPanel { Children = { left, modeButtons } }, right),
        };
    }

    Border BuildToolbar()
    {
        plugins.Populate(UiSlot.OverviewTools, overviewTools, this);
        plugins.Populate(UiSlot.Tools, tools, this);
        var toolbar = Card(Row(0, tools, overviewTools), Palette.Panel, 5);
        toolbar.HorizontalAlignment = HorizontalAlignment.Center;
        toolbar.VerticalAlignment = VerticalAlignment.Top;
        toolbar.Margin = new(0, 16);
        return toolbar;
    }

    void PopulateMapControls()
    {
        RefreshToolbars();
        mapControls.Children.Add(toolbar);
        plugins.Populate(UiSlot.Map, mapControls, this);
        AddAttribution();
#if DEBUG
        AddShaderBanner();
#endif
    }

    void AddAttribution()
    {
        var credits = Col(2, T("© OpenStreetMap contributors  ·  ODbL", UiMetrics.CaptionFont, Muted));
        plugins.Populate(UiSlot.Attribution, credits, this);
        foreach (var layer in Layers.Where(l => l.Attribution != ""))
        {
            var note = T(layer.Attribution, UiMetrics.CaptionFont, Muted);
            note.IsVisible = layer.Visible;
            layer.Changed += () => note.IsVisible = layer.Visible;
            credits.Children.Add(note);
        }
        var credit = Card(credits, Palette.Panel, 5, 5);
        credit.HorizontalAlignment = HorizontalAlignment.Right;
        credit.VerticalAlignment = VerticalAlignment.Bottom;
        credit.Margin = new(12);
        ToolTip.SetTip(credit, "https://www.openstreetmap.org/copyright");
        mapControls.Children.Add(credit);
    }

#if DEBUG
    void AddShaderBanner()
    {
        var diagnostic = Note("");
        diagnostic.Foreground = Warn;
        diagnostic.MaxLines = 5;
        var shaderBanner = Card(diagnostic, Palette.Panel, 12);
        shaderBanner.Margin = new(20, 78, 76, 0);
        shaderBanner.VerticalAlignment = VerticalAlignment.Top;
        shaderBanner.IsVisible = false;
        mapControls.Children.Add(shaderBanner);
        Map.ShaderReloaded += error =>
        {
            shaderBanner.IsVisible = error != null;
            diagnostic.Text = error == null ? "" : "Shader error · " + error;
            ToolTip.SetTip(shaderBanner, error);
        };
    }
#endif

    ScrollViewer BuildInspector()
    {
        var title = Columns(
            "*,Auto",
            inspectorTitle,
            Btn(
                "",
                () =>
                {
                    if (ApplyPendingEdits())
                        Select(null);
                },
                "close",
                "Deselect",
                flat: true
            )
        );
        title.Margin = new(16, 9, 9, 7);
        pane.Children.Add(title);
        inspector.Margin = new(17, 6, 17, 18);
        var inspectorScroll = new ScrollViewer
        {
            Content = inspector,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(inspectorScroll, 1);
        pane.Children.Add(inspectorScroll);
        return inspectorScroll;
    }

    void AddInspectorActions()
    {
        var buttons = new DockPanel { LastChildFill = false };
        plugins.Populate(UiSlot.InspectorActions, buttons, this);
        hasActions = buttons.Children.Count > 0;
        var actions = new Border
        {
            BorderBrush = Edge,
            BorderThickness = new(0, 1, 0, 0),
            Padding = new(16, 3),
            Child = buttons,
            IsVisible = buttons.Children.Count > 0,
        };
        Grid.SetRow(actions, 2);
        pane.Children.Add(actions);
    }

    Border BuildSidebar()
    {
        return new Border
        {
            Background = Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(1, 0, 0, 0),
            Child = pane,
        };
    }

    GridSplitter BuildSplitter()
    {
        var splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            Background = Edge,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        ToolTip.SetTip(splitter, "Drag to resize inspector");
        return splitter;
    }

    Grid BuildLayout(Border header)
    {
        var mapArea = new Grid { ClipToBounds = true, Background = Base };
        mapArea.Children.Add(Map);
        mapArea.Children.Add(overlay);
        mapArea.Children.Add(body);
        // Allow a dock and the inspector to share a narrow window without clipping the inspector.
        body.SizeChanged += (_, _) =>
        {
            var minimum = Math.Clamp(body.Bounds.Width - UiMetrics.InspectorWidth - 4, 300, 620);
            body.ColumnDefinitions[0].MinWidth = minimum;
            body.ColumnDefinitions[2].MaxWidth = Math.Max(318, body.Bounds.Width - minimum - 4);
        };
        foreach (var (item, control) in plugins.Build(UiSlot.Sidebar, this))
            panels.Add((plugins.Visibility(item), control));
        RefreshPanels();
        var bottom = BuildStatusBar();
        var root = new Grid { RowDefinitions = new("Auto,*,36") };
        var center = DockWorkspace(mapArea);
        Grid.SetRow(center, 1);
        Grid.SetRow(bottom, 2);
        root.Children.Add(header);
        root.Children.Add(center);
        root.Children.Add(bottom);
        return root;
    }

    Border BuildStatusBar()
    {
        var statusLeft = Row(12);
        plugins.Populate(UiSlot.StatusLeft, statusLeft, this);
        var indicators = Row(12, jobs);
        plugins.Populate(UiSlot.Status, indicators, this);
        indicators.HorizontalAlignment = HorizontalAlignment.Right;
        return new Border
        {
            Padding = new(15, 7),
            Background = Base,
            Child = Columns("Auto,*", statusLeft, indicators),
        };
    }
}
