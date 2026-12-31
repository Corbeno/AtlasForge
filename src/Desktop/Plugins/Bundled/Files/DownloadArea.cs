using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace AtlasForge;

internal sealed class DownloadArea : IEditorTool
{
    readonly TextBlock message = Ui.T("", 13, Theme.Mint, true);
    readonly Pen outline = new(Theme.Mint, 2);
    readonly SolidColorBrush fill = new(Color.FromArgb(48, 70, 225, 180));
    IPointer? pointer;
    Point start;
    Rect? bounds;
    CancellationTokenSource? request;

    internal Border Hint { get; }
    internal Func<Rect, CancellationToken, Task<List<Feature>>> Fetch { get; set; } =
        (box, token) => Task.Run(() => MapRequests.Shared.Fetch(box, token), token);

    internal DownloadArea()
    {
        Hint = Ui.Card(message);
        Hint.IsVisible = false;
        Hint.IsHitTestVisible = false;
        Hint.HorizontalAlignment = HorizontalAlignment.Center;
        Hint.VerticalAlignment = VerticalAlignment.Top;
        Hint.Margin = new Thickness(12);
    }

    public void Activate(Editor editor)
    {
        message.Text = "Drag a rectangle to download OSM data · Esc to cancel";
        Hint.IsVisible = true;
        editor.Surface.Cursor = new(StandardCursorType.Cross);
    }

    public void Deactivate(Editor editor)
    {
        request?.Cancel();
        request = null;
        Hint.IsVisible = false;
        pointer?.Capture(null);
        CaptureLost(editor);
    }

    public void CaptureLost(Editor editor)
    {
        pointer = null;
        if (request == null)
            bounds = null;
        editor.Surface.InvalidateVisual();
    }

    internal void Draw(Editor editor, DrawingContext context)
    {
        if (bounds is { } box)
            context.DrawRectangle(
                fill,
                outline,
                new Rect(editor.Camera.Screen(box.TopLeft), editor.Camera.Screen(box.BottomRight))
            );
    }

    internal static Rect Rectangle(Camera camera, Point anchor, Point end) =>
        new Rect(Mercator.Clamp(anchor), Mercator.Clamp(camera.World(end))).Normalize();

    public void Input(Editor editor, RoutedEventArgs args)
    {
        if (args is KeyEventArgs { Key: Avalonia.Input.Key.Escape })
        {
            args.Handled = true;
            editor.FinishTool();
            return;
        }
        if (args is not PointerEventArgs e)
            return;
        if (
            e is PointerPressedEventArgs press
            && press.GetCurrentPoint(editor.Surface).Properties.IsLeftButtonPressed
        )
        {
            e.Handled = true;
            if (request != null || pointer != null)
                return;
            start = editor.Camera.World(press.GetPosition(editor.Surface));
            pointer = press.Pointer;
            pointer.Capture(editor.Surface);
            return;
        }
        if (pointer != e.Pointer)
            return;
        e.Handled = true;
        bounds = Rectangle(editor.Camera, start, e.GetPosition(editor.Surface));
        editor.Surface.InvalidateVisual();
        if (e is not PointerReleasedEventArgs { InitialPressMouseButton: MouseButton.Left })
            return;
        pointer = null;
        var box = bounds.Value;
        if (Math.Min(box.Width, box.Height) * editor.Camera.Scale < UiMetrics.DragThreshold)
        {
            bounds = null;
            return;
        }
        _ = Download(editor, box);
    }

    async Task Download(Editor editor, Rect box)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(editor.DocumentLifetime);
        request = pending;
        var token = pending.Token;
        message.Text = "Downloading OSM data… · Esc to cancel";
        try
        {
            var items = await Fetch(box, token);
            token.ThrowIfCancellationRequested();
            if (items.Count == 0)
                throw new InvalidOperationException("OpenStreetMap returned no data for this area.");
            // Once merging starts, only document replacement or close can interrupt it.
            request = null;
            editor.FinishTool();
            await editor.MergeAsync(items, token);
            if (editor.Camera.Overview && editor.Camera.View.Contains(box.Center))
            {
                editor.Camera.Center = box.Center;
                editor.Camera.Zoom = Camera.EditingZoom;
                editor.View();
            }
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested)
                return;
            request = null;
            if (editor.CurrentTool == this)
                editor.FinishTool();
            await editor.Alert(
                "Download failed",
                ex is OperationCanceledException ? "The request timed out." : ex.Message
            );
        }
    }
}
