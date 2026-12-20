using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace AtlasForge;

internal sealed partial class PluginRegistry
{
    readonly Dictionary<UiSlot, Panel> slots = new();

    internal PluginEntry Owner(PluginBuilder plugin) =>
        active.First(p => p.Plugin == plugin && p.Owner.State == PluginState.Ready).Owner;

    internal Action AddCommand(PluginEntry owner, string id, EditorCommand item)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (item.Shortcut != null)
            ValidateBindings(Shortcuts.Select(s => s.Id).ToHashSet(), [item.Shortcut]);
        commands.Add(id, (owner, item));
        return () => commands.Remove(id);
    }

    internal Action AddControl(UiSlot slot, Control control)
    {
        if (!slots.TryGetValue(slot, out var panel))
            throw new ArgumentException("Choose a fixed toolbar, header, map, status or attribution slot.");
        if (control.Parent != null || control is Window)
            throw new ArgumentException("Supply an unattached control.");
        panel.Children.Add(control);
        return () => panel.Children.Remove(control);
    }
}

partial class Editor
{
    sealed class Registration(Action remove) : IDisposable
    {
        bool disposed;

        public void Dispose()
        {
            Dispatcher.UIThread.VerifyAccess();
            if (disposed)
                return;
            disposed = true;
            remove();
        }
    }

    readonly HashSet<Registration> temporary = [];
    bool runtimeReady;
    Action<DrawingContext>? overlays;

    IDisposable Register(PluginBuilder plugin, Func<PluginEntry, Action> install)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!runtimeReady)
            throw new InvalidOperationException("Register from Ready until the editor closes.");
        var remove = install(plugins.Owner(plugin));
        Registration handle = null!;
        handle = new(() =>
        {
            temporary.Remove(handle);
            remove();
            if (runtimeReady)
                Updated();
        });
        temporary.Add(handle);
        Updated();
        return handle;
        void Updated()
        {
            RefreshToolbars();
            overlay.InvalidateVisual();
            plugins.Notify(EditorEvent.ContributionsChanged, this);
        }
    }

    /// <summary>Add a temporary command with a unique ID after startup. Pass your Configure builder and dispose on the UI thread to unregister.</summary>
    public IDisposable RegisterCommand(
        PluginBuilder plugin,
        string id,
        Func<Editor, CancellationToken, Task> run,
        Shortcut? shortcut = null
    ) => Register(plugin, owner => plugins.AddCommand(owner, id, new(run, shortcut)));

    /// <summary>Append a control to a fixed slot. Dispose on the UI thread to detach it.</summary>
    public IDisposable RegisterControl(PluginBuilder plugin, UiSlot slot, Control control) =>
        Register(plugin, _ => plugins.AddControl(slot, control));

    /// <summary>Add an ordered drawing callback after startup. Dispose on the UI thread to remove it.</summary>
    public IDisposable RegisterOverlay(
        PluginBuilder plugin,
        string id,
        int order,
        Action<Editor, DrawingContext> draw
    ) => Register(plugin, _ =>
        {
            if (plugins.Resolve(p => p.Overlays).Any(o => o.Id == id) || plugin.Overlays.ContainsKey(id))
                throw new ArgumentException("Choose a unique overlay ID.");
            plugin.Overlays.Add(id, (order, draw));
            overlays = plugins.DrawOverlays(this);
            return () =>
            {
                plugin.Overlays.Remove(id);
                overlays = plugins.DrawOverlays(this);
            };
        });

    readonly StackPanel overviewTools = Ui.Row(3);
    readonly StackPanel tools = Ui.Row(3);

    void RefreshToolbars()
    {
        tools.IsVisible = !Camera.Overview;
        overviewTools.IsVisible = Camera.Overview;
        toolbar.IsVisible = (Camera.Overview ? overviewTools : tools).Children.Count > 0;
    }
}
