using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtlasForge;

internal sealed class PluginRegistry
{
    readonly Dictionary<string, (PluginEntry Owner, Contribution Item)> controls = new();
    readonly Dictionary<string, (PluginEntry Owner, EditorCommand Item)> commands = new();
    readonly Dictionary<string, (PluginEntry Owner, FeatureAction Item)> featureActions = new();
    readonly List<(PluginEntry Owner, PluginBuilder Plugin, IAtlasPlugin Instance)> active = new();

    public void Activate(PluginEntry entry, string dataRoot)
    {
        if (!entry.Enabled)
            return;
        try
        {
            var builder = new PluginBuilder(
                entry.Id,
                Path.Combine(dataRoot, "plugin-data", entry.Id),
                entry.Fail
            );
            var instance = entry.Create();
            instance.Configure(builder);
            // Only publish contributions after the complete registration succeeds.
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
            active.Add((entry, builder, instance));
            entry.Active = true;
        }
        catch (Exception ex)
        {
            entry.Fail(ex);
        }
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

    public bool HasShortcut(Shortcut shortcut) => commands.Values.Any(c => c.Item.Shortcut == shortcut);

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
        Invoke(command.Owner, command.Item.Run, editor);
        return true;
    }

    public void Input(Editor editor, RoutedEventArgs args)
    {
        for (int i = active.Count - 1; i >= 0 && !args.Handled; i--)
        {
            var (owner, plugin, _) = active[i];
            foreach (var run in plugin.Inputs)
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
