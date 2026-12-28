using Avalonia.Controls;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

internal sealed class PluginSettingsPage
{
    readonly Editor editor;
    readonly PluginStore store;
    readonly StackPanel list = Col(8);
    readonly StackPanel review = Col(6);
    readonly TextBox link = Field("https://host/owner/repo.git");
    readonly TextBlock feedback = Note("");
    readonly StackPanel actions;
    readonly List<PluginRow> rows = [];
    bool updating;

    record PluginRow(
        PluginEntry Entry,
        CheckBox Toggle,
        TextBlock State,
        TextBlock RequiredBy,
        TextBlock Info,
        TextBlock Failure,
        Button Retry
    );

    public PluginSettingsPage(Editor editor)
    {
        this.editor = editor;
        store = editor.store;
        feedback.Text = store.Warning ?? "";
        feedback.Foreground = Warn;
        actions = Row(
            8,
            Btn("Import Git repo", async () => await ImportAsync(true), "plus"),
            Btn("Choose plugin", async () => await ImportAsync(false), "open")
        );
        review.DetachedFromVisualTree += (_, _) =>
        {
            if (review.Children.Count == 0)
                return;
            review.Children.Clear();
            list.IsEnabled = actions.IsEnabled = true;
        };
        editor.sections.SelectionChanged += (_, _) =>
        {
            if (editor.sections.SelectedIndex == editor.sections.Items.Count - 1)
                Refresh();
        };
    }

    public Control Build()
    {
        Refresh();
        return Col(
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
    }

    static void Reveal(Control control) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(
            () => control.BringIntoView(),
            Avalonia.Threading.DispatcherPriority.Loaded
        );

    void Refresh()
    {
        review.Children.Clear();
        rows.Clear();
        list.Children.Clear();
        AddProviderSelectors();
        foreach (var group in store.Entries.GroupBy(e => e.Bundled))
        {
            list.Children.Add(Section(group.Key ? "Bundled" : "Imported"));
            foreach (var entry in group)
                AddPluginRow(entry);
        }
        UpdateAll();
    }

    void UpdateAll()
    {
        updating = true;
        try
        {
            var plan = new PluginPlan(store.Entries);
            foreach (var row in rows)
                UpdateRow(row, plan);
        }
        finally
        {
            updating = false;
        }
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
        if (changes.Count == 1)
            Save(changes, enable);
        else
            ReviewChanges(changes, enable);
    }

    void Save(IReadOnlyList<PluginEntry> changes, bool enable)
    {
        feedback.Text = store.SetEnabled(changes, enable) ?? "";
        review.Children.Clear();
        list.IsEnabled = actions.IsEnabled = true;
        UpdateAll();
    }

    void ReviewChanges(IReadOnlyList<PluginEntry> changes, bool enable)
    {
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
        var confirm = Btn(
            enable ? "Enable all" : "Disable all",
            () => Save(changes, enable),
            "check",
            accent: true
        );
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

    void AddProviderSelectors()
    {
        foreach (
            var capability in store.Entries.SelectMany(e => e.Manifest.Capabilities.Keys).Distinct().Order()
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
                        providers.Select(e => $"{e.Name} ({e.Id}) · {e.Manifest.Capabilities[capability]}")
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
    }

    void AddPluginRow(PluginEntry entry)
    {
        var toggle = new CheckBox { Content = entry.Name, IsChecked = entry.Enabled };
        var state = T("", 12, Muted);
        var manifest = entry.Manifest;
        list.Children.Add(Columns("*,Auto", toggle, state));
        list.Children.Add(
            Note($"{entry.Id} · v{manifest.Version}" + (manifest.Author == "" ? "" : " · " + manifest.Author))
        );
        if (manifest.Api != "*")
            list.Children.Add(Note($"Requires SDK {manifest.Api} · installed {PluginHost.ApiVersion}"));
        var contracts = editor
            .plugins.ServiceTypes.Where(type => editor.plugins.Provides(entry.Id, type))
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
            editor.RetryPlugin(entry.Id);
            UpdateAll();
        });
        list.Children.Add(retry);
        if (!entry.Bundled)
            ToolTip.SetTip(toggle, "SHA-256 · " + entry.StateKey);
        rows.Add(new(entry, toggle, state, requiredBy, info, failure, retry));
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (!updating && entry.Enabled != toggle.IsChecked)
                Change(entry, toggle.IsChecked == true);
        };
    }

    void UpdateRow(PluginRow row, PluginPlan plan)
    {
        var entry = row.Entry;
        var dependents = store
            .Entries.Where(e =>
                e.Manifest.Dependencies.Any(d =>
                    PluginPlan.Resolve(store.Entries, d, true) == entry && !d.Optional
                )
            )
            .Select(e => e.Name)
            .ToArray();
        row.RequiredBy.IsVisible = dependents.Length > 0;
        row.RequiredBy.Text = "Required by " + string.Join(", ", dependents);
        row.Toggle.IsChecked = entry.Enabled;
        var issue = plan.Errors.GetValueOrDefault(entry);
        row.State.Text = StateText(entry, issue);
        row.Info.Text = string.Join(
            "\n",
            entry.Manifest.Dependencies.Select(dep => DescribeDependency(dep, plan))
        );
        row.Info.IsVisible = row.Info.Text != "";
        row.Failure.Text = issue ?? entry.Error ?? "";
        row.Retry.IsVisible = entry.Faults.Any();
        foreach (var fault in entry.Faults)
            row.Failure.Text +=
                $"\n{fault.Contribution} ({fault.Count}{(fault.Suspended ? ", suspended" : "")}) {fault.Message}";
        row.Failure.IsVisible = row.Failure.Text != "";
    }

    static string StateText(PluginEntry entry, string? issue)
    {
        if (issue != null)
            return "Blocked";
        if (entry.State == PluginState.Failed && entry.Enabled)
            return "Failed";
        if (entry.Enabled != entry.Active)
            return entry.Enabled ? "On next start" : "Off next start";
        return entry.Active ? "Active" : "Off";
    }

    string DescribeDependency(Dependency dep, PluginPlan plan)
    {
        var provider = PluginPlan.Resolve(store.Entries, dep, true);
        var status = ProviderStatus(dep, provider, plan);
        return $"{(dep.Optional ? "Optional" : "Requires")} · {dep.Id} {dep.Range} · {provider?.Id} {status}";
    }

    static string ProviderStatus(Dependency dep, PluginEntry? provider, PluginPlan plan)
    {
        if (provider == null)
            return "missing";
        if (!dep.Capability && !dep.Matches(provider.Manifest.Version))
            return $"incompatible v{provider.Manifest.Version}";
        if (!provider.Enabled)
            return "disabled";
        if (plan.Errors.ContainsKey(provider))
            return "blocked";
        if (provider.Active)
            return "active";
        return provider.Error != null ? "failed" : "enabled";
    }

    async Task ImportAsync(bool git)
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
                    .GetTopLevel(actions)!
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
}
