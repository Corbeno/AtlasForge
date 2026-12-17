using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

partial class Editor
{
    /// <summary>Offers to restart after plugin changes. Checks unsaved work before launching the next process.</summary>
    async Task OfferRestart()
    {
        var message =
            "Restart AtlasForge to apply your plugin changes. If you choose Later, the changes will apply next time you open the app.";
        if (Program.Args.Contains("--safe-mode"))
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
            SaveView();
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("Could not locate AtlasForge.");
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            if (
                Path.GetFileNameWithoutExtension(executable)
                    .Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            )
                start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
            foreach (var arg in Program.Args)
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
    Control PluginSettings()
    {
        var list = Col(8);
        var link = Field("https://host/owner/repo.git");
        var feedback = Note(store.Warning ?? "");
        feedback.Foreground = Warn;
        StackPanel page = null!;
        StackPanel actions = null!;
        actions = Row(
            8,
            Btn("Import Git repo", () => Import(true), "plus"),
            Btn("Choose DLL", () => Import(false), "open")
        );
        page = Col(
            12,
            Section("Import a plugin"),
            Note(
                "Choose a compiled plugin or enter an HTTPS Git repository with one DLL at its root. Imports start disabled."
            ),
            link,
            actions,
            feedback,
            Note(
                "Only enable plugins you trust. Plugins run with full access to your account and files. Faulty shaders can stall the GPU. Restart AtlasForge to apply changes."
            ),
            list
        );

        void Refresh()
        {
            list.Children.Clear();
            foreach (var group in store.Entries.GroupBy(e => e.Bundled))
            {
                list.Children.Add(Section(group.Key ? "Bundled" : "Imported"));
                foreach (var entry in group)
                {
                    var toggle = new CheckBox { Content = entry.Name, IsChecked = entry.Enabled };
                    var state = T("", 12, Muted);
                    void Update()
                    {
                        state.Text =
                            entry.Enabled != entry.Active
                                ? entry.Enabled
                                    ? "On next start"
                                    : "Off next start"
                                : entry.Active
                                    ? "Active"
                                    : "Off";
                    }
                    Update();
                    toggle.IsCheckedChanged += (_, _) =>
                    {
                        if (entry.Enabled == toggle.IsChecked)
                            return;
                        var error = store.Toggle(entry, toggle.IsChecked == true);
                        if (error != null)
                        {
                            feedback.Text = error;
                            toggle.IsChecked = entry.Enabled;
                            return;
                        }
                        Update();
                    };
                    list.Children.Add(Columns("*,Auto", toggle, state));
                    if (entry.Error != null)
                        list.Children.Add(Note(entry.Error));
                }
            }
        }
        async void Import(bool git)
        {
            list.IsEnabled = actions.IsEnabled = false;
            feedback.Text = "Importing…";
            try
            {
                PluginEntry item;
                if (git)
                {
                    var url = link.Text?.Trim() ?? "";
                    item = await Task.Run(() => store.ImportGit(url));
                }
                else
                {
                    var files = await TopLevel
                        .GetTopLevel(page)!
                        .StorageProvider.OpenFilePickerAsync(
                            new()
                            {
                                Title = "Import AtlasForge plugin",
                                FileTypeFilter = [new("Plugin assembly") { Patterns = ["*.dll"] }],
                            }
                        );
                    if (files.Count == 0)
                    {
                        feedback.Text = "";
                        return;
                    }
                    using var stream = await files[0].OpenReadAsync();
                    item = await Task.Run(() => store.Install(stream));
                }
                store.Entries.Add(item);
                feedback.Text = item.Name + " imported. Enable it below if you trust its source.";
                Refresh();
            }
            catch (Exception ex)
            {
                feedback.Text = "Import failed · " + ex.Message;
            }
            finally
            {
                list.IsEnabled = actions.IsEnabled = true;
            }
        }
        Refresh();
        sections.SelectionChanged += (_, _) =>
        {
            if (sections.SelectedIndex == sections.Items.Count - 1)
                Refresh();
        };
        return page;
    }
}
