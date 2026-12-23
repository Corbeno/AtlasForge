using Avalonia.Controls;

namespace AtlasForge;

/// <summary>A task the user can select in the mode menu. Use a stable, plugin-prefixed ID.</summary>
/// <param name="Id">Stable key used for favorites and activation.</param>
/// <param name="Name">Selector label.</param>
/// <param name="Description">Searchable tooltip.</param>
/// <param name="Icon">Artwork for the selector and favorite button.</param>
/// <param name="EntryTool">Tool to activate on entering detail, or null for the normal default.</param>
/// <param name="Behavior">Optional implementation of contracts recognized by other plugins.</param>
public sealed record EditorMode(
    string Id,
    string Name,
    string Description,
    UiIcon Icon,
    string? EntryTool = null,
    object? Behavior = null
);

partial class PluginBuilder
{
    internal readonly Dictionary<string, (EditorMode Mode, Action<ModeSession> Enter)> Modes = [];

    /// <summary>Register a task. Enter runs once per activation and can attach temporary contributions.</summary>
    public void Mode(EditorMode mode, Action<ModeSession> enter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mode.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(mode.Name);
        ArgumentNullException.ThrowIfNull(enter);
        On(EditorEvent.Starting, _ => mode.Icon.Geometry());
        Modes.Add(mode.Id, (mode, enter));
    }
}

/// <summary>Contributions owned by one mode activation, released in reverse order on exit.</summary>
public sealed class ModeSession
{
    readonly Stack<Action> cleanup = new();
    readonly PluginBuilder plugin;
    readonly PluginRegistry registry;
    bool ended;

    internal ModeSession(Editor editor, PluginBuilder owner, PluginRegistry plugins)
    {
        Editor = editor;
        plugin = owner;
        registry = plugins;
    }

    /// <summary>The window using this mode.</summary>
    public Editor Editor { get; }

    /// <summary>Release subscriptions or other resources when leaving this mode.</summary>
    public void OnExit(Action action)
    {
        ObjectDisposedException.ThrowIf(ended, this);
        cleanup.Push(action);
    }

    /// <summary>Attach a control to a fixed slot for this mode.</summary>
    public void Control(UiSlot slot, Control control)
    {
        ObjectDisposedException.ThrowIf(ended, this);
        OnExit(Editor.RegisterControl(plugin, slot, control).Dispose);
    }

    /// <summary>Hide a fixed slot contribution by ID until exit.</summary>
    public void Hide(string id)
    {
        ObjectDisposedException.ThrowIf(ended, this);
        OnExit(registry.HideControl(id));
    }

    /// <summary>Add a tool available only while this mode is active.</summary>
    public void Tool(string id, IEditorTool tool, ToolOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(ended, this);
        OnExit(registry.ModeTool(plugin, id, tool, options ?? new()));
    }

    /// <summary>Add or replace a command. A replacement inherits the existing shortcut unless supplied.</summary>
    public void Command(string id, Action<Editor> run, Shortcut? shortcut = null)
    {
        ObjectDisposedException.ThrowIf(ended, this);
        OnExit(Editor.InstallModeCommand(plugin, id, run, shortcut).Dispose);
    }

    internal void Dispose()
    {
        ended = true;
        while (cleanup.TryPop(out var action))
            try
            {
                action();
            }
            catch (Exception ex)
            {
                PluginHost.Log(ex.ToString());
            }
    }
}

partial class PluginRegistry
{
    internal readonly Dictionary<Contribution, Control> fixedControls = new(
        ReferenceEqualityComparer.Instance
    );

    internal Action HideControl(string id)
    {
        if (
            !controls.TryGetValue(id, out var entry)
            || !fixedControls.TryGetValue(entry.Item, out var control)
            || control.Parent is not Panel panel
        )
            return () => { };
        var index = panel.Children.IndexOf(control);
        panel.Children.RemoveAt(index);
        return () => panel.Children.Insert(Math.Min(index, panel.Children.Count), control);
    }

    internal Action ModeTool(PluginBuilder plugin, string id, IEditorTool tool, ToolOptions options)
    {
        tools.Add(id, (Owner(plugin), tool, options));
        return () => tools.Remove(id);
    }

    internal Action ModeCommand(PluginEntry owner, string id, Action<Editor> run, Shortcut? shortcut)
    {
        var replaced = commands.TryGetValue(id, out var old);
        if (replaced)
            commands.Remove(id);
        void Restore()
        {
            if (replaced)
                commands[id] = old;
        }
        try
        {
            var remove = AddCommand(
                owner,
                id,
                new(
                    (e, _) =>
                    {
                        run(e);
                        return Task.CompletedTask;
                    },
                    shortcut ?? old.Item?.Shortcut
                )
            );
            return () =>
            {
                remove();
                Restore();
            };
        }
        catch
        {
            Restore();
            throw;
        }
    }

    internal IEnumerable<(PluginBuilder Plugin, EditorMode Mode, Action<ModeSession> Enter)> Modes =>
        active
            .SelectMany(p => p.Plugin.Modes.Values.Select(m => (p.Plugin, m.Mode, m.Enter)))
            .GroupBy(m => m.Mode.Id)
            .Select(g => g.Last());
}
