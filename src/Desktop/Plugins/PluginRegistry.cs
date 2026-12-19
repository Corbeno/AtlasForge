using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtlasForge;

internal sealed class PluginRegistry
{
    readonly Dictionary<Type, Dictionary<string, object>> services = new();
    readonly List<(int Priority, PluginEntry Owner, Action<Editor, RoutedEventArgs> Run)> inputs = [];
    readonly Dictionary<string, (PluginEntry Owner, IEditorTool Tool)> tools = new();
    public IEnumerable<string> ToolIds => tools.Keys;

    public (PluginEntry Owner, IEditorTool Tool)? Tool(string id) =>
        tools.TryGetValue(id, out var tool) ? tool : null;

    readonly Dictionary<string, (PluginEntry Owner, Contribution Item)> controls = new();
    readonly Dictionary<string, (PluginEntry Owner, EditorCommand Item)> commands = new();
    readonly Dictionary<string, (PluginEntry Owner, FeatureAction Item)> featureActions = new();
    readonly List<(PluginEntry Owner, PluginBuilder Plugin, IAtlasPlugin Instance)> active = new();

    public void Start(
        IEnumerable<PluginEntry> entries,
        string dataRoot,
        bool safeMode = false,
        string? target = null
    )
    {
        var plan = new PluginPlan(entries.Where(e => !safeMode || e.Bundled));
        foreach (var (entry, error) in plan.Errors)
        {
            entry.Error = error;
            entry.State = PluginState.Failed;
        }
        var needed = new HashSet<PluginEntry>();
        void Include(PluginEntry entry)
        {
            if (!needed.Add(entry))
                return;
            foreach (var dep in entry.Manifest.Dependencies)
                if (plan.Provider(dep) is { } provider)
                    Include(provider);
        }
        if (target != null)
        {
            var root = plan.Order.SingleOrDefault(e => e.Id == target)
                ?? throw new InvalidOperationException(
                    $"Plugin {target} is unavailable. {plan.Errors.FirstOrDefault(e => e.Key.Id == target).Value}"
                );
            Include(root);
        }
        foreach (var entry in plan.Order.Where(e => target == null || needed.Contains(e)))
        {
            foreach (var dependency in entry.Manifest.Dependencies)
            {
                var provider = plan.Provider(dependency);
                if (provider?.Active == true)
                {
                    entry.Providers[provider.Id] = provider;
                    if (dependency.Capability)
                        entry.Capabilities[dependency.Id] = provider;
                }
                else if (!dependency.Optional)
                {
                    entry.Error = $"Required plugin {dependency.Id} failed: {provider?.Error}";
                    break;
                }
            }
            if (entry.Error == null)
                Activate(entry, dataRoot);
            else
                entry.State = PluginState.Failed;
        }
        // Optional cycles can finish wiring once every provider has configured.
        foreach (var entry in plan.Order.Where(e => e.Active))
        foreach (var dependency in entry.Manifest.Dependencies.Where(d => d.Optional))
            if (plan.Provider(dependency) is { Active: true } provider)
            {
                entry.Providers[provider.Id] = provider;
                if (dependency.Capability)
                    entry.Capabilities[dependency.Id] = provider;
            }
    }

    public void Activate(PluginEntry entry, string dataRoot)
    {
        if (!entry.Enabled)
            return;
        try
        {
            var builder = new PluginBuilder(
                entry.Id,
                Path.Combine(dataRoot, "plugin-data", entry.Bundled ? entry.Id : "user." + entry.Id),
                entry.Fail
            )
            {
                AssetReader = path => entry.Package?.Open(path),
            };
            var instance = entry.Create();
            instance.Configure(builder);
            ValidateShortcuts(builder);
            // Only publish contributions after the complete registration succeeds.
            Publish(entry, builder);
            active.Add((entry, builder, instance));
            entry.Active = true;
            entry.State = PluginState.Configured;
        }
        catch (Exception ex)
        {
            entry.Fail(ex);
            entry.State = PluginState.Failed;
        }
    }

    public IEnumerable<Shortcut> Shortcuts => RegisteredShortcuts();

    IEnumerable<Shortcut> RegisteredShortcuts(PluginBuilder? replacing = null)
    {
        foreach (var (id, command) in commands)
            if (replacing?.Commands.ContainsKey(id) != true && command.Item.Shortcut is { } shortcut)
                yield return shortcut;
        foreach (var entry in active)
        foreach (var shortcut in entry.Plugin.LocalShortcuts)
            yield return shortcut;
    }

    void ValidateShortcuts(PluginBuilder builder)
    {
        var ids = RegisteredShortcuts(builder).Select(s => s.Id).ToHashSet();
        var bindings = builder.Commands.Values.Select(c => c?.Shortcut).OfType<Shortcut>();
        foreach (var shortcut in bindings.Concat(builder.LocalShortcuts))
        {
            if (string.IsNullOrWhiteSpace(shortcut.Id) || !ids.Add(shortcut.Id))
                throw new ArgumentException($"Missing or duplicate shortcut ID '{shortcut.Id}'.");
            if (
                string.IsNullOrWhiteSpace(shortcut.Section)
                || string.IsNullOrWhiteSpace(shortcut.Name)
                || shortcut.Scope == 0
                || (shortcut.Scope & ~(ShortcutScope.Editor | ShortcutScope.Settings | ShortcutScope.Presets))
                    != 0
                || shortcut.Defaults.Count == 0
                || shortcut.Defaults.Any(k =>
                    !k.IsValid
                    || (k.IsTypingKey && shortcut.Scope is ShortcutScope.Tags or ShortcutScope.Presets)
                )
                || shortcut.Defaults.Distinct().Count() != shortcut.Defaults.Count
            )
                throw new ArgumentException($"Invalid shortcut '{shortcut.Id}'.");
        }
    }

    void Publish(PluginEntry entry, PluginBuilder builder)
    {
        foreach (var (id, item) in builder.Controls)
            if (item == null)
                controls.Remove(id);
            else
                controls[id] = (entry, item);
        foreach (var (id, item) in builder.Commands)
            if (item == null)
                commands.Remove(id);
            else
                commands[id] = (entry, item);
        foreach (var (id, item) in builder.FeatureActions)
            if (item == null)
                featureActions.Remove(id);
            else
                featureActions[id] = (entry, item);
        foreach (var (type, service) in builder.Services)
        {
            if (!services.TryGetValue(type, out var providers))
                services[type] = providers = new();
            providers[entry.Id] = service;
        }
        foreach (var (id, tool) in builder.Tools)
            tools[id] = (entry, tool);

        foreach (var input in builder.Inputs.AsEnumerable().Reverse())
        {
            var index = inputs.FindIndex(i => i.Priority <= input.Priority);
            inputs.Insert(index < 0 ? inputs.Count : index, (input.Priority, entry, input.Run));
        }
    }

    public async Task InitializeAsync(Editor editor, Action? refreshGraphics = null)
    {
        foreach (var (owner, builder, instance) in active.ToArray())
        {
            var started = false;
            try
            {
                foreach (var dep in owner.Manifest.Dependencies.Where(d => !d.Optional))
                {
                    var source = (dep.Capability ? owner.Capabilities : owner.Providers).GetValueOrDefault(
                        dep.Id
                    );
                    if (source?.State != PluginState.Ready)
                        throw new InvalidOperationException(
                            $"Required {dep.Id} failed to initialize. {source?.Error}"
                        );
                }
                owner.State = PluginState.Initializing;
                started = true;
                foreach (var handler in builder.Events.Where(e => e.Event == EditorEvent.Starting))
                    handler.Run(editor);
                if (instance is IPluginLifecycle lifecycle)
                    await lifecycle.InitializeAsync(editor, Lifetime);
                owner.State = PluginState.Ready;
            }
            catch (Exception ex)
            {
                if (started)
                    await Stop(owner, builder, instance, editor);
                owner.Fail(ex);
                owner.State = PluginState.Failed;
                owner.Active = false;
                active.RemoveAll(a => a.Owner == owner);
                controls.Clear();
                commands.Clear();
                featureActions.Clear();
                tools.Clear();
                services.Clear();
                inputs.Clear();
                foreach (var a in active)
                    Publish(a.Owner, a.Plugin);
                refreshGraphics?.Invoke();
            }
        }
    }

    static async Task Stop(PluginEntry owner, PluginBuilder builder, IAtlasPlugin instance, Editor editor)
    {
        owner.State = PluginState.Stopping;
        foreach (var handler in builder.Events.Where(e => e.Event == EditorEvent.Closed))
            Invoke(owner, handler.Run, editor);
        if (instance is IPluginLifecycle lifecycle)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await lifecycle.ShutdownAsync(timeout.Token);
            }
            catch (Exception ex)
            {
                owner.Fail(ex);
            }
        }
        owner.State = PluginState.Stopped;
        owner.Active = false;
    }

    public async Task ShutdownAsync(Editor editor)
    {
        foreach (var a in active.AsEnumerable().Reverse())
            await Stop(a.Owner, a.Plugin, a.Instance, editor);
    }

    public Task<int> RunCli(string id, string command, string[] args, CancellationToken token)
    {
        var builder = active.FirstOrDefault(a => a.Owner.Id == id).Plugin;
        if (builder == null || !builder.Cli.TryGetValue(command, out var run))
            throw new InvalidOperationException($"Unavailable plugin command {id} {command}.");
        return run(args, token);
    }

    public RenderPipeline Graphics()
    {
        var pipeline = new RenderPipeline();
        foreach (var (_, plugin, _) in active)
        {
            foreach (var (id, source) in plugin.Shaders)
            {
                if (!pipeline.Shaders.TryGetValue(id, out var definitions))
                    pipeline.Shaders[id] = definitions = [];
                definitions.Add(source);
            }
            foreach (var (id, pass) in plugin.Passes)
                if (pass == null)
                    pipeline.Passes.Remove(id);
                else
                    pipeline.Passes[id] = pass;
        }
        return pipeline;
    }

    public bool Provides(string id, Type type) =>
        services.TryGetValue(type, out var providers) && providers.ContainsKey(id);

    public IEnumerable<Type> ServiceTypes => services.Keys;

    public T? GetService<T>(string? provider = null)
        where T : class
    {
        if (!services.TryGetValue(typeof(T), out var values))
            return null;
        return (provider == null ? values.Values.LastOrDefault() : values.GetValueOrDefault(provider)) as T;
    }

    public IReadOnlyDictionary<string, T> GetServices<T>()
        where T : class =>
        services.TryGetValue(typeof(T), out var values)
            ? values.ToDictionary(v => v.Key, v => (T)v.Value)
            : new Dictionary<string, T>();

    public void Changed(Editor editor, DocumentChange change)
    {
        foreach (var (owner, builder, _) in active)
        foreach (var handler in builder.Changes)
            Invoke(owner, e => handler(e, change), editor);
    }

    public T? Find<T>()
        where T : class => active.Select(p => p.Instance).OfType<T>().LastOrDefault();

    public IEnumerable<(string Action, string Gesture)> Gestures => active.SelectMany(p => p.Plugin.Gestures);

    public bool CheckEdits(bool apply)
    {
        foreach (var (owner, _, plugin) in active)
        {
            if (plugin is not IEditBuffer buffer)
                continue;
            try
            {
                if (buffer.HasPendingEdits && (!apply || !buffer.ApplyEdits()))
                    return false;
            }
            catch (Exception ex)
            {
                owner.Fail(ex);
                return false;
            }
        }
        return true;
    }

    public bool HasCommand(string id) => commands.ContainsKey(id);

    public bool Has(UiSlot slot) => controls.Values.Any(c => c.Item.Slot == slot);

    public bool HasShortcut(Shortcut shortcut) => Shortcuts.Contains(shortcut);

    public IEnumerable<string> CommandIds => commands.Keys;

    public IEnumerable<(string Id, FeatureAction Item, string Keys)> FeatureMenu(Editor editor)
    {
        foreach (var (id, (owner, item)) in featureActions.OrderBy(pair => pair.Value.Item.Order))
        {
            if (!commands.TryGetValue(id, out var command))
                continue;
            try
            {
                if (item.Available?.Invoke(editor) == false)
                    continue;
            }
            catch (Exception ex)
            {
                owner.Fail(ex);
                continue;
            }
            var binding = command.Item.Shortcut;
            yield return (
                id,
                item,
                binding != null && binding.Scope.HasFlag(ShortcutScope.Editing) ? binding.Keys : ""
            );
        }
    }

    public IEnumerable<(Contribution Item, Control Content)> Build(UiSlot slot, Editor editor)
    {
        foreach (
            var (owner, item) in controls.Values.Where(c => c.Item.Slot == slot).OrderBy(c => c.Item.Order)
        )
        {
            Control? control = null;
            try
            {
                if (slot == UiSlot.Settings)
                    IconAssets.Geometry(item.Icon);
                control = item.Build(editor);
                if (control == null || control.Parent != null || control is Window)
                    throw new InvalidOperationException("Return a new, unattached control.");
            }
            catch (Exception ex)
            {
                owner.Fail(ex);
                continue;
            }
            yield return (item, control);
        }
    }

    public void Populate(UiSlot slot, Panel panel, Editor editor)
    {
        foreach (var (_, control) in Build(slot, editor))
            panel.Children.Add(control);
    }

    public void Notify(EditorEvent when, Editor editor)
    {
        foreach (var (owner, plugin, _) in active)
        foreach (var (kind, run) in plugin.Events)
            if (kind == when)
                Invoke(owner, run, editor);
    }

    public bool Run(string id, Editor editor)
    {
        if (!commands.TryGetValue(id, out var command))
            return false;
        _ = Execute(id, command, editor, default);
        return true;
    }

    CancellationTokenSource lifetime = new();
    public CancellationToken Lifetime => lifetime.Token;

    public void EndLifetime(bool renew)
    {
        var previous = lifetime;
        if (renew)
            lifetime = new();
        try
        {
            previous.Cancel();
        }
        catch (AggregateException ex)
        {
            PluginHost.Log(ex.ToString());
        }
        if (renew)
            previous.Dispose();
    }

    public Task<bool> RunAsync(string id, Editor editor, CancellationToken token) =>
        commands.TryGetValue(id, out var command)
            ? Execute(id, command, editor, token)
            : Task.FromResult(false);

    async Task<bool> Execute(
        string id,
        (PluginEntry Owner, EditorCommand Item) command,
        Editor editor,
        CancellationToken token
    )
    {
        var failed = command.Owner;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(Lifetime, token);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            var wrappers = active
                .SelectMany(a => a.Plugin.Wrappers.Where(w => w.Id == id).Select(w => (a.Owner, w.Run)))
                .ToArray();

            async Task InvokeAt(int index)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (index == wrappers.Length)
                {
                    await command.Item.Run(editor, linked.Token);
                    return;
                }
                var wrapper = wrappers[index];
                bool called = false;
                Exception? downstream = null;
                async Task Next()
                {
                    if (called)
                        throw new InvalidOperationException("Command continuation already called.");
                    called = true;
                    try
                    {
                        await InvokeAt(index + 1);
                    }
                    catch (Exception ex)
                    {
                        downstream = ex;
                        throw;
                    }
                }
                try
                {
                    await wrapper.Run(editor, Next, linked.Token);
                }
                catch (Exception ex) when (ex != downstream)
                {
                    failed = wrapper.Owner;
                    throw;
                }
            }
            await InvokeAt(0);
            return true;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            failed.Fail(ex);
            return false;
        }
    }

    public void Input(Editor editor, RoutedEventArgs args)
    {
        foreach (var (_, owner, run) in inputs)
        {
            if (args.Handled)
                return;
            try
            {
                run(editor, args);
            }
            catch (Exception ex)
            {
                owner.Fail(ex);
            }
        }
    }

    public bool Shortcut(Editor editor, KeyEventArgs key, ShortcutScope scope)
    {
        foreach (var (id, command) in commands.Reverse())
            if (command.Item.Shortcut is { } binding && (scope & binding.Scope) != 0 && binding.Matches(key))
                return Run(id, editor);
        return false;
    }

    static void Invoke(PluginEntry owner, Action<Editor> run, Editor editor)
    {
        try
        {
            run(editor);
        }
        catch (Exception ex)
        {
            owner.Fail(ex);
        }
    }
}
