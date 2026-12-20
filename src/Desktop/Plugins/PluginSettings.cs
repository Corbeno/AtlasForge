using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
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
    public bool Suspended => Count >= 3;
}

partial class Editor
{
    /// <summary>Failures recorded by guarded plugin callbacks in this window.</summary>
    public IReadOnlyList<PluginFault> PluginFaults => plugins.Owners.SelectMany(o => o.Faults).ToArray();

    /// <summary>Allow the plugin's failing callbacks to run again and refresh the map.</summary>
    public void RetryPlugin(string id)
    {
        plugins.Owners.FirstOrDefault(o => o.Id == id)?.Retry();
        BindRules();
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
    Control PluginSettings()
    {
        var list = Col(8);
        var review = Col(6);
        void Reveal(Control control) =>
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => control.BringIntoView(),
                Avalonia.Threading.DispatcherPriority.Loaded
            );
        var link = Field("https://host/owner/repo.git");
        var feedback = Note(store.Warning ?? "");
        feedback.Foreground = Warn;
        StackPanel page = null!;
        StackPanel actions = null!;
        actions = Row(
            8,
            Btn("Import Git repo", () => Import(true), "plus"),
            Btn("Choose plugin", () => Import(false), "open")
        );
        page = Col(
            12,
            Section("Import a plugin"),
            Note(
                "Choose a compiled plugin or enter an HTTPS Git repository with one DLL or .afplugin archive at its root. Imports start disabled."
            ),
            link,
            actions,
            feedback,
            Note(
                "Only enable plugins you trust. Plugins run with full access to your account and files. Faulty shaders can stall the GPU. Restart AtlasForge to apply changes."
            ),
            review,
            list
        );

        void Refresh()
        {
            review.Children.Clear();
            var updates = new List<Action<PluginPlan>>();
            var updating = false;
            void UpdateAll()
            {
                updating = true;
                var plan = new PluginPlan(store.Entries);
                foreach (var update in updates)
                    update(plan);
                updating = false;
            }
            void Change(PluginEntry entry, bool enable)
            {
                feedback.Text = "";
                review.Children.Clear();
                IReadOnlyList<PluginEntry> changes;
                try
                {
                    changes = store.ChangesFor(entry, enable);
                }
                catch (InvalidOperationException ex)
                {
                    feedback.Text = ex.Message;
                    Reveal(feedback);
                    UpdateAll();
                    return;
                }
                void Save()
                {
                    feedback.Text = store.SetEnabled(changes, enable) ?? "";
                    review.Children.Clear();
                    list.IsEnabled = actions.IsEnabled = true;
                    UpdateAll();
                }
                if (changes.Count == 1)
                {
                    Save();
                    return;
                }
                UpdateAll();
                list.IsEnabled = actions.IsEnabled = false;
                review.Children.Add(
                    Note(
                        enable
                            ? "Enable these required plugins together?"
                            : "These plugins depend on the selection and will also be disabled."
                    )
                );
                var approvals = new List<CheckBox>();
                var confirm = Btn(enable ? "Enable all" : "Disable all", Save, "check", accent: true);
                foreach (var item in changes)
                {
                    if (enable && !item.Bundled)
                    {
                        var approval = new CheckBox
                        {
                            Content = $"I trust {item.Name} ({item.Id}) v{item.Manifest.Version}",
                        };
                        ToolTip.SetTip(approval, item.StateKey);
                        approvals.Add(approval);
                        confirm.IsEnabled = false;
                        approval.IsCheckedChanged += (_, _) =>
                            confirm.IsEnabled = approvals.All(box => box.IsChecked == true);
                        review.Children.Add(approval);
                    }
                    else
                        review.Children.Add(Note(item.Name + " · " + item.Id));
                }
                Reveal(review);
                var cancel = Btn("Cancel", () =>
                {
                    review.Children.Clear();
                    list.IsEnabled = actions.IsEnabled = true;
                });
                review.Children.Add(Row(8, confirm, cancel));
            }

            list.Children.Clear();
            foreach (
                var capability in store
                    .Entries.SelectMany(e => e.Manifest.Capabilities.Keys)
                    .Distinct()
                    .Order()
            )
            {
                var providers = store
                    .Entries.Where(e => e.Manifest.Capabilities.ContainsKey(capability))
                    .ToArray();
                list.Children.Add(Note("Provider for " + capability));
                var picker = new ComboBox
                {
                    ItemsSource = new[] { "Automatic" }
                        .Concat(
                            providers.Select(e =>
                                $"{e.Name} ({e.Id}) · {e.Manifest.Capabilities[capability]}"
                            )
                        )
                        .ToList(),
                    SelectedIndex = Array.FindIndex(providers, e => e.Preferred.Contains(capability)) + 1,
                };
                picker.SelectionChanged += (_, _) =>
                {
                    if (updating || picker.SelectedIndex < 0)
                        return;
                    feedback.Text = store.SelectProvider(
                        capability,
                        picker.SelectedIndex == 0 ? null : providers[picker.SelectedIndex - 1]
                    ) ?? "";
                    UpdateAll();
                };
                list.Children.Add(picker);
            }
            foreach (var group in store.Entries.GroupBy(e => e.Bundled))
            {
                list.Children.Add(Section(group.Key ? "Bundled" : "Imported"));
                foreach (var entry in group)
                {
                    var toggle = new CheckBox { Content = entry.Name, IsChecked = entry.Enabled };
                    var state = T("", 12, Muted);
                    var manifest = entry.Manifest;
                    list.Children.Add(Columns("*,Auto", toggle, state));
                    list.Children.Add(
                        Note(
                            $"{entry.Id} · v{manifest.Version}"
                                + (manifest.Author == "" ? "" : " · " + manifest.Author)
                        )
                    );
                    if (manifest.Api != "*")
                        list.Children.Add(
                            Note($"Requires SDK {manifest.Api} · installed {PluginHost.ApiVersion}")
                        );
                    var contracts = plugins
                        .ServiceTypes.Where(type => plugins.Provides(entry.Id, type))
                        .Select(type => type.Name)
                        .ToArray();
                    if (contracts.Length > 0)
                        list.Children.Add(Note("Services · " + string.Join(", ", contracts)));
                    if (manifest.Description != "")
                        list.Children.Add(Note(manifest.Description));
                    var requiredBy = Note("");
                    list.Children.Add(requiredBy);
                    var info = Note("");
                    list.Children.Add(info);
                    var failure = Note("");
                    failure.Foreground = Warn;
                    list.Children.Add(failure);
                    var retry = Btn("Retry callbacks", () =>
                    {
                        RetryPlugin(entry.Id);
                        UpdateAll();
                    });
                    list.Children.Add(retry);
                    if (!entry.Bundled)
                        ToolTip.SetTip(toggle, "SHA-256 · " + entry.StateKey);
                    updates.Add(plan =>
                    {
                        var dependents = store
                            .Entries.Where(e =>
                                e.Manifest.Dependencies.Any(d =>
                                    PluginPlan.Resolve(store.Entries, d, true) == entry && !d.Optional
                                )
                            )
                            .Select(e => e.Name)
                            .ToArray();
                        requiredBy.IsVisible = dependents.Length > 0;
                        requiredBy.Text = "Required by " + string.Join(", ", dependents);
                        toggle.IsChecked = entry.Enabled;
                        var issue = plan.Errors.GetValueOrDefault(entry);
                        state.Text =
                            issue != null ? "Blocked"
                            : entry.State == PluginState.Failed && entry.Enabled ? "Failed"
                            : entry.Enabled != entry.Active
                                ? entry.Enabled ? "On next start"
                                    : "Off next start"
                            : entry.Active ? "Active"
                            : "Off";
                        info.Text = string.Join(
                            "\n",
                            manifest.Dependencies.Select(dep =>
                            {
                                var provider = PluginPlan.Resolve(store.Entries, dep, true);
                                var status =
                                    provider == null ? "missing"
                                    : !dep.Capability && !dep.Matches(provider.Manifest.Version)
                                        ? $"incompatible v{provider.Manifest.Version}"
                                    : !provider.Enabled ? "disabled"
                                    : plan.Errors.ContainsKey(provider) ? "blocked"
                                    : provider.Active ? "active"
                                    : provider.Error != null ? "failed"
                                    : "enabled";
                                return $"{(dep.Optional ? "Optional" : "Requires")} · {dep.Id} {dep.Range} · {provider?.Id} {status}";
                            })
                        );
                        info.IsVisible = info.Text != "";
                        failure.Text = issue ?? entry.Error ?? "";
                        retry.IsVisible = entry.Faults.Any();
                        foreach (var fault in entry.Faults)
                            failure.Text +=
                                $"\n{fault.Contribution} ({fault.Count}{(fault.Suspended ? ", suspended" : "")}) {fault.Message}";
                        failure.IsVisible = failure.Text != "";
                    });
                    toggle.IsCheckedChanged += (_, _) =>
                    {
                        if (!updating && entry.Enabled != toggle.IsChecked)
                            Change(entry, toggle.IsChecked == true);
                    };
                }
            }
            UpdateAll();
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
                                FileTypeFilter = [new("Plugin") { Patterns = ["*.dll", "*.afplugin"] }],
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
        review.DetachedFromVisualTree += (_, _) =>
        {
            if (review.Children.Count == 0)
                return;
            review.Children.Clear();
            list.IsEnabled = actions.IsEnabled = true;
        };
        Refresh();
        sections.SelectionChanged += (_, _) =>
        {
            if (sections.SelectedIndex == sections.Items.Count - 1)
                Refresh();
        };
        return page;
    }
}
