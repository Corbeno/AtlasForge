using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

internal sealed class PluginSettingsPage
{
    readonly Editor editor;
    readonly PluginStore store;
    readonly StackPanel list = Col(3);
    readonly StackPanel review = Col(6);
    readonly TextBox link = Field("https://host/owner/repo.git");
    readonly TextBlock feedback = Note("");
    readonly StackPanel actions;
    readonly Grid gitImport;
    readonly List<PluginRow> rows = [];
    readonly List<(string Capability, Grid Row, ComboBox Picker)> selectors = [];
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
        feedback.IsVisible = feedback.Text.Length > 0;
        feedback.Foreground = Warn;
        gitImport = Columns("*,Auto", link, Btn("Import", async () => await ImportAsync(true), accent: true));
        gitImport.ColumnSpacing = 8;
        gitImport.IsVisible = false;
        ToolTip.SetTip(link, "HTTPS repository with one DLL or .afplugin package at its root");
        actions = Col(
            8,
            Row(
                8,
                Btn(
                    "Import file",
                    async () => await ImportAsync(false),
                    "open",
                    "Choose a DLL or .afplugin package"
                ),
                Btn(
                    "Import from Git",
                    () =>
                    {
                        gitImport.IsVisible = !gitImport.IsVisible;
                        if (gitImport.IsVisible)
                            link.Focus();
                    },
                    "plus"
                )
            ),
            gitImport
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
        return Col(10, actions, feedback, review, list);
    }

    void Feedback(string? message)
    {
        feedback.Text = message ?? "";
        feedback.IsVisible = !string.IsNullOrEmpty(message);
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
        selectors.Clear();
        list.Children.Clear();
        AddProviderSelectors();
        foreach (
            var group in store
                .Entries.OrderBy(e => e.Bundled)
                .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .GroupBy(e => e.Bundled)
        )
        {
            list.Children.Add(Section(group.Key ? "Bundled" : "Imported"));
            if (!group.Key)
                list.Children.Add(
                    Note("Only enable plugins you trust. They can access your files and stall the GPU.")
                );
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
            foreach (var (capability, row, picker) in selectors)
                UpdateProvider(plan, capability, row, picker);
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
        Feedback(null);
        review.Children.Clear();
        IReadOnlyList<PluginEntry> changes;
        try
        {
            changes = store.ChangesFor(entry, enable);
        }
        catch (InvalidOperationException ex)
        {
            Feedback(ex.Message);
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
        Feedback(store.SetEnabled(changes, enable));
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
            var capability in store
                .Entries.SelectMany(e => e.Manifest.Capabilities.Keys)
                .Concat(store.Preferences.Select(p => p.Capability))
                .Distinct()
                .Order()
        )
        {
            var name = capability.StartsWith("atlas.", StringComparison.Ordinal)
                ? System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(
                    capability[6..].Replace('-', ' ')
                )
                : capability;
            var picker = new ComboBox { MaxWidth = 270 };
            picker.SelectionChanged += (_, _) =>
            {
                if (updating || picker.SelectedItem is not ComboBoxItem { IsEnabled: true } choice)
                    return;
                Feedback(store.SelectProvider(capability, choice.Tag as PluginEntry));
                UpdateAll();
            };
            ToolTip.SetTip(picker, capability);
            Avalonia.Automation.AutomationProperties.SetName(picker, name + " provider");
            var row = Columns("*,Auto", T(name + " provider"), picker);
            selectors.Add((capability, row, picker));
            list.Children.Add(row);
        }
    }

    void UpdateProvider(PluginPlan plan, string capability, Grid row, ComboBox picker)
    {
        var preferredId = store.Preferences.FirstOrDefault(p => p.Capability == capability).Id;
        var providers = plan.Choices(capability).ToArray();
        row.IsVisible = providers.Length > 1 || preferredId != null;
        if (!row.IsVisible)
            return;
        var choices = new List<ComboBoxItem> { new() { Content = "Automatic" } };
        var selected = 0;
        foreach (var provider in providers)
        {
            if (provider.Id == preferredId)
                selected = choices.Count;
            var label = providers.Any(p => p != provider && p.Name == provider.Name)
                ? $"{provider.Name} ({provider.Id})"
                : provider.Name;
            choices.Add(new() { Content = label, Tag = provider });
        }
        if (preferredId != null && selected == 0)
        {
            var entry = store.Entries.FirstOrDefault(e => e.Id == preferredId);
            var status =
                entry != null && plan.Errors.ContainsKey(entry)
                    ? "blocked · Automatic"
                    : "unavailable · Automatic";
            selected = choices.Count;
            choices.Add(new() { Content = $"{entry?.Name ?? preferredId} ({status})", IsEnabled = false });
        }
        picker.ItemsSource = choices;
        picker.SelectedIndex = selected;
    }

    void AddPluginRow(PluginEntry entry)
    {
        var toggle = new CheckBox
        {
            IsChecked = entry.Enabled,
            MinWidth = 0,
            Width = 20,
        };
        Avalonia.Automation.AutomationProperties.SetName(toggle, entry.Name);
        var state = T("", 12, Muted);
        var manifest = entry.Manifest;
        var details = Col(4);
        details.IsVisible = false;
        details.Margin = new(32, 0, 4, 10);
        var arrow = Icon("chevron", Text);
        var rotation = new RotateTransform(-90);
        arrow.RenderTransform = rotation;
        var more = Btn(
            "",
            () =>
            {
                details.IsVisible = !details.IsVisible;
                rotation.Angle = details.IsVisible ? 0 : -90;
            },
            tip: $"Details for {entry.Name}",
            flat: true
        );
        more.Content = Columns("*,Auto,Auto", T(entry.Name), state, arrow);
        more.HorizontalAlignment = HorizontalAlignment.Stretch;
        more.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        more.Resources["ButtonBackgroundPointerOver"] = Raised;
        state.Margin = new(8, 0, 8, 0);
        Avalonia.Automation.AutomationProperties.SetName(more, $"Details for {entry.Name}");
        if (manifest.Description != "")
        {
            ToolTip.SetTip(toggle, manifest.Description);
            details.Children.Add(Note(manifest.Description));
        }
        list.Children.Add(Columns("Auto,*", toggle, more));
        list.Children.Add(details);
        details.Children.Add(
            Note($"{entry.Id} · v{manifest.Version}" + (manifest.Author == "" ? "" : " · " + manifest.Author))
        );
        if (manifest.Api != "*")
            details.Children.Add(Note($"Requires SDK {manifest.Api} · installed {PluginHost.ApiVersion}"));
        var contracts = editor
            .plugins.ServiceTypes.Where(type => editor.plugins.Provides(entry.Id, type))
            .Select(type => type.Name)
            .ToArray();
        if (contracts.Length > 0)
            details.Children.Add(Note("Services · " + string.Join(", ", contracts)));
        var requiredBy = Note("");
        details.Children.Add(requiredBy);
        var info = Note("");
        details.Children.Add(info);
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
                e.Enabled
                && e.Manifest.Dependencies.Any(d =>
                    !d.Optional && (plan.Provider(d) ?? PluginPlan.Resolve(store.Entries, d, true)) == entry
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
        var faults = entry.Faults.ToArray();
        row.Retry.IsVisible = faults.Length != 0;
        var failure = issue ?? entry.Error;
        var messages = new List<string>();
        if (failure != null && !faults.Any(f => f.Message == failure))
            messages.Add(failure);
        foreach (var fault in faults)
            messages.Add(
                $"{fault.Contribution} ({fault.Count}{(fault.Suspended ? ", suspended" : "")}) {fault.Message}"
            );
        row.Failure.Text = string.Join("\n", messages);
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
        return "";
    }

    string DescribeDependency(Dependency dep, PluginPlan plan)
    {
        var provider = plan.Provider(dep) ?? PluginPlan.Resolve(store.Entries, dep, true);
        var status = ProviderStatus(dep, provider, plan);
        var label = provider?.Name ?? dep.Id;
        var contract = dep.Capability ? dep.Id + " " : "";
        return $"{(dep.Optional ? "Optional" : "Requires")} · {label} · {contract}{dep.Range} · {status}";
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
        Feedback("Importing…");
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
                    Feedback(null);
                    return;
                }
                using var stream = await files[0].OpenReadAsync();
                item = await Task.Run(() => store.Install(stream));
            }
            store.Entries.Add(item);
            Feedback(item.Name + " imported and disabled.");
            gitImport.IsVisible = false;
            link.Text = "";
            Refresh();
        }
        catch (Exception ex)
        {
            Feedback("Import failed · " + ex.Message);
        }
        finally
        {
            list.IsEnabled = actions.IsEnabled = true;
        }
    }
}
