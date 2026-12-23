using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

public sealed partial class BuildingsPlugin
{
    readonly Dictionary<string, (Button Button, string Title, UiIcon Icon)> toolButtons = [];
    CheckBox squareToggle = null!;

    void Highlight(string? active)
    {
        foreach (var (id, item) in toolButtons)
        {
            var selected = id == active;
            var ink = selected ? Palette.Mint : Palette.Text;
            item.Button.Background = selected ? Palette.ActiveTool : Brushes.Transparent;
            item.Button.Content = Row(7, Icon(item.Icon, ink), T(item.Title, color: ink, bold: true));
        }
    }

    Control BuildingToolbar(ModeSession mode, UiIcon squaredIcon)
    {
        Button Tool(string id, string title, UiIcon icon, string command)
        {
            var button = editor.GetShortcut(command) is { } shortcut
                ? editor.CommandButton(title, icon, shortcut, flat: true)
                : Btn(title, () => editor.Run(command), icon, flat: true);
            button.Padding = new(8, 7);
            toolButtons[id] = (button, title, icon);
            return button;
        }
        var tools = Row(
            3,
            Tool("editing.select", "Select", editor.GetIcon("editing.select")!, "Select"),
            Tool("editing.point", "Point", "point", "Point"),
            Tool("editing.way", "Way", "way", "Way"),
            Tool("editing.area", "Area", "area", "Area")
        );
        var buildings = Row(
            3,
            Rule(true),
            Tool(AreaId, "Squared Area", squaredIcon, squaredArea.Id),
            Tool(ToolId, "Rectangle", "home", rectangle.Id)
        );

        autoSquare = editor.Preferences.Get("buildings.autoSquare", true);
        merge = editor.Preferences.Get("buildings.merge", true);
        squareToggle = Toggle("Auto square", autoSquare, value =>
        {
            autoSquare = value;
            editor.SetPreference("buildings.autoSquare", value);
            editor.Surface.InvalidateVisual();
        });
        squareToggle.Bind(
            ToolTip.TipProperty,
            new Avalonia.Data.Binding(nameof(Shortcut.Tip)) { Source = square }
        );
        var mergeToggle = Toggle("Auto merge", merge, value =>
        {
            merge = value;
            editor.SetPreference("buildings.merge", value);
            editor.Surface.InvalidateVisual();
        });
        ToolTip.SetTip(
            mergeToggle,
            "Merge touching or overlapping rectangles with identical tags drawn this session"
        );
        var settings = Row(10, Picker(), Rule(true), squareToggle, mergeToggle);
        settings.Margin = new(6, 0, 8, 0);
        var bar = new WrapPanel
        {
            Children = { tools, buildings, settings },
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        void Resize() => bar.MaxWidth = Math.Max(1, editor.Surface.Bounds.Width - 32);
        void SizeChanged(object? sender, SizeChangedEventArgs args) => Resize();
        Resize();
        editor.Surface.SizeChanged += SizeChanged;
        mode.OnExit(() =>
        {
            editor.Surface.SizeChanged -= SizeChanged;
            toolButtons.Clear();
        });
        return bar;
    }
}
