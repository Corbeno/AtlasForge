#if DEBUG
using System.Reflection.Metadata;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

[assembly: MetadataUpdateHandler(typeof(AtlasForge.HotReload))]

namespace AtlasForge;

static class HotReload
{
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        // The runtime can call this on a worker thread. Keep all editor state on the UI thread.
        Dispatcher.UIThread.Post(() =>
        {
            if (
                Application.Current?.ApplicationLifetime
                    is IClassicDesktopStyleApplicationLifetime { MainWindow: Editor editor }
                && editor.IsVisible
            )
                editor.RefreshAfterUpdate(updatedTypes);
        });
    }
}

partial class Editor
{
    /// <summary>Refreshes affected map styles and controls after a code update while preserving pending tag edits.</summary>
    internal void RefreshAfterUpdate(Type[]? types)
    {
        bool Changed(Type target) =>
            types == null || types.Length == 0 || types.Any(t => t == target || t.DeclaringType == target);

        // Styles and anchors are baked into meshes. Use the normal background build and
        // keep the previous GPU buffers visible until their replacements are ready.
        if (
            types?.Any(t => plugins.OwnsAssembly(t.Assembly)) == true
            || Changed(typeof(Mesh))
            || Changed(typeof(PenStyle))
            || Changed(typeof(Label))
            || Changed(typeof(Feature))
            || Changed(typeof(Shape))
        )
        {
            Doc.Index.InvalidateAll();
            Map.Rebuild(Doc.Index);
        }
        if (Changed(typeof(Editor)) || Changed(typeof(Ui)))
        {
            if (!HasPendingEdits && !inspector.IsKeyboardFocusWithin)
                RefreshInspector();
        }
        overlay.InvalidateVisual();
        Map.RequestNextFrameRendering();
    }
}
#endif
