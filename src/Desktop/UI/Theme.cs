using Avalonia.Media;

namespace AtlasForge;

/// <summary>Shared brushes for controls that match the editor. Use these brushes without changing them.</summary>
public static class Theme
{
    private static SolidColorBrush Ink(string hex) => new(Color.Parse("#" + hex));

    /// <summary>Background for the window and input fields.</summary>
    public static readonly IBrush Base = Ink("101721");

    /// <summary>Background for toolbars, cards and side panels.</summary>
    public static readonly IBrush Panel = Ink("151F2B");

    /// <summary>Background for regular buttons.</summary>
    public static readonly IBrush Raised = Ink("223042");

    /// <summary>Border and divider color.</summary>
    public static readonly IBrush Edge = Ink("304052");

    /// <summary>Main text and icon color.</summary>
    public static readonly IBrush Text = Ink("EEF5FA");

    /// <summary>Color for hints and secondary text.</summary>
    public static readonly IBrush Muted = Ink("A1B3C8");

    /// <summary>Accent for primary actions and highlights.</summary>
    public static readonly IBrush Mint = Ink("60E2BF");

    /// <summary>Dark text and icons on a mint background.</summary>
    public static readonly IBrush Deep = Ink("092C29");

    /// <summary>Color for warnings and errors.</summary>
    public static readonly IBrush Warn = Ink("FFA58E");

    /// <summary>Background for the selected tool or option.</summary>
    public static readonly IBrush ActiveTool = Ink("245349");
}
