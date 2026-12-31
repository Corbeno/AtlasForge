using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtlasForge;

internal sealed partial class PluginRegistry
{
    readonly record struct ServiceRegistration(PluginEntry Owner, object Service);

    readonly Dictionary<Type, Dictionary<string, ServiceRegistration>> services = new();
    readonly List<(int Priority, PluginEntry Owner, Action<Editor, RoutedEventArgs> Run)> inputs = [];
    readonly Dictionary<string, (PluginEntry Owner, IEditorTool Tool, ToolOptions Options)> tools = new();
    public string? DefaultTool => active.Select(a => a.Plugin.DefaultTool).LastOrDefault(id => id != null);

    internal IEnumerable<(PluginEntry Owner, string Id, T Item)> Resolve<T>(
        Func<PluginBuilder, Dictionary<string, T?>> select
    )
        where T : struct
    {
        var winners = new Dictionary<string, (PluginEntry Owner, string Id, T Item)>();
        foreach (var entry in active)
        foreach (var (id, item) in select(entry.Plugin))
            if (item is { } value)
                winners[id] = (entry.Owner, id, value);
            else
                winners.Remove(id);
        return winners.Values;
    }

    readonly Dictionary<Type, string> selectedSources = new();

    internal void SelectSource<T>(string id) => selectedSources[typeof(T)] = id;

    internal string? SourceId<T>()
    {
        var available = services.GetValueOrDefault(typeof(T));
        if (
            selectedSources.TryGetValue(typeof(T), out var selected)
            && available?.ContainsKey(selected) == true
        )
            return selected;
        return available?.Keys.LastOrDefault();
    }

    internal void WithSource<T>(string operation, Action<T> run)
        where T : class
    {
        if (!services.TryGetValue(typeof(T), out var entries) || entries.Count == 0)
            return;
        var (owner, source) = entries[SourceId<T>()!];
        owner.Attempt($"source/{typeof(T).Name}/{operation}", run, (T)source);
    }

    public IEnumerable<PluginEntry> Owners => active.Select(x => x.Owner);

    public Func<Shape, FeatureStyle> StyleResolver()
    {
        var rules = Resolve(p => p.Styles)
            .OrderBy(r => r.Item.Order)
            .Select(r => (r.Owner, r.Item, Key: "style/" + r.Id))
            .ToArray();
        return shape =>
        {
            FeatureStyle style = default;
            foreach (var rule in rules)
                if (!rule.Owner.Suspended(rule.Key))
                    try
                    {
                        style = rule.Item.Apply(shape, style);
                    }
                    catch (Exception ex)
                    {
                        rule.Owner.Fault(rule.Key, ex);
                    }
            return style;
        };
    }

    public (
        Action<Avalonia.Media.DrawingContext> Draw,
        Func<Avalonia.Point, Kind?, Key?> Pick
    ) ResolveOverlays(Editor editor)
    {
        var layers = Resolve(p => p.Overlays)
            .OrderBy(x => x.Item.Order)
            .Select(x => (x.Owner, x.Item, DrawKey: "overlay/" + x.Id, PickKey: "pick/" + x.Id))
            .ToArray();
        void Draw(Avalonia.Media.DrawingContext dc)
        {
            foreach (var layer in layers)
            {
                try
                {
                    if (!layer.Owner.Suspended(layer.DrawKey))
                        layer.Item.Draw(editor, dc);
                }
                catch (Exception ex)
                {
                    layer.Owner.Fault(layer.DrawKey, ex);
                }
            }
        }

        Key? Pick(Avalonia.Point position, Kind? kind)
        {
            for (int i = layers.Length - 1; i >= 0; i--)
            {
                var layer = layers[i];
                if (layer.Item.Pick is not { } pick || layer.Owner.Suspended(layer.DrawKey))
                    continue;
                var callback = layer.PickKey;
                if (layer.Owner.Suspended(callback))
                    continue;
                try
                {
                    if (pick(editor, position) is { } key && (kind == null || key.Type == kind))
                        return key;
                }
                catch (Exception ex)
                {
                    layer.Owner.Fault(callback, ex);
                }
            }
            return null;
        }
        return (Draw, Pick);
    }

    public UiIcon? GetIcon(string id) =>
        active.Select(a => a.Plugin.Icons.GetValueOrDefault(id)).LastOrDefault(i => i != null);

    internal bool OwnsAssembly(System.Reflection.Assembly assembly) =>
        active.Any(a => a.Instance.GetType().Assembly == assembly);

    public IEnumerable<string> ToolIds => tools.Keys;

    public (PluginEntry Owner, IEditorTool Tool, ToolOptions Options)? Tool(string id) =>
        tools.TryGetValue(id, out var tool) ? tool : null;

    readonly Dictionary<string, (PluginEntry Owner, Contribution Item)> controls = new();
    readonly Dictionary<string, (PluginEntry Owner, EditorCommand Item)> commands = new();
    readonly Dictionary<
        (string Menu, string Command),
        (PluginEntry Owner, FeatureAction Item)
    > featureActions = new();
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
        ValidateBindings(ids, bindings.Concat(builder.LocalShortcuts));
    }

    static void ValidateBindings(HashSet<string> ids, IEnumerable<Shortcut> bindings)
    {
        foreach (var shortcut in bindings)
        {
            if (string.IsNullOrWhiteSpace(shortcut.Id) || !ids.Add(shortcut.Id))
                throw new ArgumentException($"Missing or duplicate shortcut ID '{shortcut.Id}'.");
            if (
                string.IsNullOrWhiteSpace(shortcut.Section)
                || string.IsNullOrWhiteSpace(shortcut.Name)
                || shortcut.Scope == null
                || shortcut.Defaults.Count == 0
                || shortcut.Defaults.Any(k => !k.IsValid || (k.IsTypingKey && shortcut.Scope.ProtectTyping))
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
            providers[entry.Id] = new(entry, service);
        }
        foreach (var (id, tool) in builder.Tools)
            tools[id] = (entry, tool, builder.Options[id]);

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
        foreach (var (owner, plugin, _) in active)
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
                {
                    var key = $"render/{id}";
                    pipeline.Passes[id] = pass with
                    {
                        OnFailure = ex => owner.Fault(key, ex, pause: true),
                        Paused = () => owner.Suspended(key),
                    };
                }
        }
        return pipeline;
    }

    public bool Provides(string id, Type type) =>
        services.TryGetValue(type, out var providers) && providers.ContainsKey(id);

    public IEnumerable<Type> ServiceTypes => services.Keys;

    internal PluginEntry? CapabilityProvider(string consumer, string capability) =>
        Owners.FirstOrDefault(e => e.Active && e.Id == consumer)?.Capabilities.GetValueOrDefault(capability)
            is { Active: true } provider
            ? provider
            : null;

    internal Func<TArg, TResult> BindCapability<TService, TArg, TResult>(
        string consumer,
        string capability,
        string operation,
        Func<TService, TArg, TResult> invoke,
        TResult fallback
    )
        where TService : class
    {
        var provider = CapabilityProvider(consumer, capability);
        if (provider == null || GetService<TService>(provider.Id) is not { } service)
            return _ => fallback;
        var key = $"capability/{capability}/{operation}";
        return argument =>
        {
            if (!provider.Active || provider.Suspended(key))
                return fallback;
            try
            {
                return invoke(service, argument);
            }
            catch (Exception error)
            {
                provider.Fault(key, error);
                return fallback;
            }
        };
    }

    public T? GetService<T>(string? provider = null)
        where T : class
    {
        if (!services.TryGetValue(typeof(T), out var values))
            return null;
        provider ??= SourceId<T>();
        return provider != null && values.TryGetValue(provider, out var entry) ? entry.Service as T : null;
    }

    public IReadOnlyDictionary<string, T> GetServices<T>()
        where T : class =>
        services.TryGetValue(typeof(T), out var values)
            ? values.ToDictionary(v => v.Key, v => (T)v.Value.Service)
            : new Dictionary<string, T>();

    public void Changed(Editor editor, DocumentChange change)
    {
        foreach (var (owner, builder, _) in active)
            for (int i = 0; i < builder.Changes.Count; i++)
            {
                var handler = builder.Changes[i];
                owner.Attempt($"document/{i}", () => handler(editor, change));
            }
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
            if (owner.Suspended("edit-buffer"))
                return false;
            try
            {
                if (buffer.HasPendingEdits && (!apply || !buffer.ApplyEdits()))
                    return false;
            }
            catch (Exception ex)
            {
                owner.Fault("edit-buffer", ex);
                return false;
            }
        }
        return true;
    }

    public bool HasMenu(string name) => featureActions.Keys.Any(k => k.Menu == name);

    public bool HasCommand(string id) => commands.ContainsKey(id);

    public bool Has(UiSlot slot) => controls.Values.Any(c => c.Item.Slot == slot);

    public IEnumerable<string> CommandIds => commands.Keys;

    public IEnumerable<(string Id, FeatureAction Item, string Keys)> FeatureMenu(
        Editor editor,
        string menu = "feature"
    )
    {
        var entries = new List<(string Id, FeatureAction Item, string Keys)>();
        foreach (var (key, (owner, item)) in featureActions)
        {
            if (key.Menu != menu)
                continue;
            var resolved = item;
            var id = key.Command;
            if (owner.Suspended($"menu/{menu}/{id}") || !commands.TryGetValue(id, out var command))
                continue;
            try
            {
                if (item.Available?.Invoke(editor!) == false)
                    continue;
                if (item.Promote?.Invoke(editor!) is int order)
                    resolved = item with { Group = "", Order = order, Section = "" };
            }
            catch (Exception ex)
            {
                owner.Fault($"menu/{menu}/{id}", ex);
                continue;
            }
            var binding = command.Item.Shortcut;
            entries.Add(
                (
                    id,
                    resolved,
                    binding != null
                    && binding.Scope.Overlaps(
                        editor?.Camera.Overview == true ? ShortcutScope.Overview : ShortcutScope.Editing
                    )
                        ? binding.Keys
                        : ""
                )
            );
        }
        return entries.OrderBy(entry => entry.Item.Order);
    }

    public IEnumerable<(Contribution Item, Control Content)> Build(UiSlot slot, Editor editor)
    {
        foreach (
            var (id, (owner, item)) in controls
                .Where(c => c.Value.Item.Slot == slot)
                .OrderBy(c => c.Value.Item.Order)
        )
        {
            var key = $"control/{id}";
            if (owner.Suspended(key))
                continue;
            Control? control = null;
            try
            {
                if (
                    slot == UiSlot.Inspector
                    && !(
                        item.Visible?.Invoke(editor)
                        ?? (editor.Selected is { } selected && editor.Doc.Find(selected) != null)
                    )
                )
                    continue;
                if (slot == UiSlot.Settings)
                    item.Icon!.Geometry();
                control = item.Build(editor);
                if (control == null || control.Parent != null || control is Window)
                    throw new InvalidOperationException("Return a new, unattached control.");
            }
            catch (Exception ex)
            {
                owner.Fault(key, ex);
                continue;
            }
            yield return (item, control);
        }
    }

    public Func<Editor, bool> Visibility(Contribution item)
    {
        var pair = controls.First(c => ReferenceEquals(c.Value.Item, item));
        var owner = pair.Value.Owner;
        var key = $"visibility/{pair.Key}";
        return e =>
        {
            if (owner.Suspended(key))
                return false;
            try
            {
                return item.Visible!(e);
            }
            catch (Exception ex)
            {
                owner.Fault(key, ex);
                return false;
            }
        };
    }

    public void Populate(UiSlot slot, Panel panel, Editor editor)
    {
        slots[slot] = panel;
        foreach (var (item, control) in Build(slot, editor))
        {
            fixedControls[item] = control;
            panel.Children.Add(control);
        }
    }

    public void Notify(EditorEvent when, Editor editor)
    {
        foreach (var (owner, plugin, _) in active)
            for (int i = 0; i < plugin.Events.Count; i++)
            {
                var (kind, run, key) = plugin.Events[i];
                if (kind == when)
                    owner.Attempt(key, run, editor);
            }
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
        var key = "command/" + id;
        if (failed.Suspended(key))
            return false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(Lifetime, token);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            var wrappers = active
                .SelectMany(a => a.Plugin.Wrappers.Where(w => w.Id == id).Select(w => (a.Owner, w.Run)))
                .ToArray();

            // A failing guard must never silently authorize the wrapped command.
            if (wrappers.Any(w => w.Owner.Suspended("wrapper/" + id)))
                return false;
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
                    key = "wrapper/" + id;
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
            failed.Fault(key, ex);
            return false;
        }
    }

    public void Input(Editor editor, RoutedEventArgs args, bool? beforeTool = null)
    {
        for (int i = 0; i < inputs.Count; i++)
        {
            var (priority, owner, run) = inputs[i];
            if (beforeTool.HasValue && (priority > 0) != beforeTool.Value)
                continue;
            if (args.Handled)
                return;
            owner.Attempt($"input/{i}", () => run(editor, args));
        }
    }

    public bool Shortcut(Editor editor, KeyEventArgs key, ShortcutScope scope)
    {
        string? match = null;
        foreach (var (id, command) in commands)
            if (command.Item.Shortcut is { } binding && scope.Overlaps(binding.Scope) && binding.Matches(key))
                match = id;
        return match != null && Run(match, editor);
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
