using Avalonia.Controls;
using Avalonia.Layout;

namespace AtlasForge;

/// <summary>Shared presentation for editing tools.</summary>
public static class Drawing
{
    internal const string Select = "editing.select";
    internal const string Point = "editing.point";
    internal const string Way = "editing.way";
    internal const string Area = "editing.area";
    internal static readonly string[] All = [Select, Point, Way, Area];

    /// <summary>Create a hidden bottom map hint with a cancel action. Show it while your tool is active.</summary>
    public static Border Hint(Editor editor, Control label, Button finish, Control? options = null)
    {
        var cancel = editor.GetShortcut("Cancel") is { } shortcut
            ? editor.CommandButton("", "close", shortcut, flat: true)
            : Ui.Btn("", editor.CancelTool, "close", "Cancel", flat: true);
        var row = Ui.Row(9, label, finish, cancel);
        if (options != null)
            row.Children.Insert(1, options);
        var panel = Ui.Card(row, Theme.Panel, 6);
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Bottom;
        panel.Margin = new(0, 0, 0, 46);
        panel.IsVisible = false;
        return panel;
    }
}
