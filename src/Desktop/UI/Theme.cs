using Avalonia.Media;

namespace AtlasForge;

internal static class Theme
{
    private static SolidColorBrush Ink(string hex) => new(Color.Parse("#" + hex));

    public static readonly IBrush Base = Ink("101721");
    public static readonly IBrush Panel = Ink("151F2B");
    public static readonly IBrush Raised = Ink("223042");
    public static readonly IBrush Edge = Ink("304052");
    public static readonly IBrush Text = Ink("EEF5FA");
    public static readonly IBrush Muted = Ink("A1B3C8");
    public static readonly IBrush Mint = Ink("60E2BF");
    public static readonly IBrush Deep = Ink("092C29");
    public static readonly IBrush Warn = Ink("FFA58E");
    public static readonly IBrush ActiveTool = Ink("245349");
}
