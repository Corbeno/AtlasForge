using System.Diagnostics;
using Avalonia.Controls;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>A failing callback in the current editor session.</summary>
/// <param name="PluginId">Owner of the callback.</param>
/// <param name="Contribution">Callback category and identifier.</param>
/// <param name="Count">Failures since the last retry.</param>
/// <param name="Message">Most recent exception message.</param>
public sealed record PluginFault(string PluginId, string Contribution, int Count, string Message)
{
    /// <summary>True when the editor skips this callback until retry.</summary>
    public bool Suspended => Pause || Count >= 3;
    internal bool Pause { get; init; }
}

partial class Editor
{
    /// <summary>Failures recorded by guarded plugin callbacks in this window.</summary>
    public IReadOnlyList<PluginFault> PluginFaults => plugins.Owners.SelectMany(o => o.Faults).ToArray();

    /// <summary>Allow the plugin's failing callbacks to run again and refresh the map.</summary>
    public void RetryPlugin(string id)
    {
        if (plugins.Owners.FirstOrDefault(o => o.Id == id) is not { } owner)
            return;
        var capture = owner.Faults.Any(f => f.Contribution.StartsWith("builder/", StringComparison.Ordinal));
        owner.Retry();
        if (capture)
            Map.BuildMesh = plugins.ResolveMeshBuilder(this, MapRenderer.EmptyMesh);
        indexed.Clear();
        plugins.BindRules(Doc);
        Doc.Index.InvalidateAll();
        Map.Rebuild(Doc.Index);
        View();
    }

    /// <summary>Offers to restart after plugin changes. Checks unsaved work before launching the next process.</summary>
    async Task OfferRestart()
    {
        var message =
            "Restart AtlasForge to apply your plugin changes. If you choose Later, the changes will apply next time you open the app.";
        if (PluginHost.Args.Contains("--safe-mode"))
            message += " Restarting now will leave safe mode and load all enabled plugins.";
        if (!await Ask("Restart AtlasForge?", message, "Restart now", "Later"))
            return;
        if (busy)
        {
            await Ask("Restart unavailable", "Wait for the file operation to finish.", "OK");
            return;
        }
        if (!await MayDiscard())
            return;
        try
        {
            plugins.Notify(EditorEvent.Restarting, this);
            docking.SaveDockSession();
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("Could not locate AtlasForge.");
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            if (
                Path.GetFileNameWithoutExtension(executable)
                    .Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            )
                start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
            foreach (var arg in PluginHost.Args)
                if (arg != "--safe-mode")
                    start.ArgumentList.Add(arg);
            using var next = Process.Start(start)
                ?? throw new InvalidOperationException("The new process did not start.");
        }
        catch (Exception error)
        {
            await Ask(
                "Restart failed",
                error.Message + " Your changes are saved. Restart AtlasForge manually to apply them.",
                "OK"
            );
            return;
        }
        closing = true;
        Close();
    }

    /// <summary>Lists installed plugins, saves toggle changes and imports new plugins in the disabled state.</summary>
    Control PluginSettings() => new PluginSettingsPage(this).Build();
}
