namespace AtlasForge;

/// <summary>Host startup options and diagnostics available to plugins.</summary>
public static class PluginHost
{
    /// <summary>Root of the current AtlasForge profile. Use PluginBuilder.DataDirectory for plugin-specific files.</summary>
    public static string DataRoot =>
        Path.Combine(
            Environment.GetEnvironmentVariable("ATLASFORGE_DATA")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AtlasForge"
        );

    /// <summary>Version used to check RequiresApi declarations.</summary>
    public static Version ApiVersion { get; } =
        Version.Parse(typeof(PluginHost).Assembly.GetName().Version!.ToString(3));

    internal static void Initialize(string[] args, Action<string> write)
    {
        Args = Array.AsReadOnly(args);
        log = write;
    }

    static Action<string>? log;

    /// <summary>Read-only startup arguments.</summary>
    public static IReadOnlyList<string> Args { get; private set; } = [];

    /// <summary>Write a diagnostic to the editor log.</summary>
    /// <param name="message">Diagnostic text for the host log. Use Editor.Alert for messages the user must see.</param>
    public static void Log(string message) => log?.Invoke(message);
}
