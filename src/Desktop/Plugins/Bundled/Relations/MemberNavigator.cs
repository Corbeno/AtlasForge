using Avalonia.Controls;
using Avalonia.Media;
using static AtlasForge.Ui;

namespace AtlasForge;

internal sealed class MemberNavigator
{
    Editor editor = null!;
    Key? memberPreview;
    CancellationTokenSource? memberRequest;
    IFeatureLoader? Loader =>
        !editor.IsLocal && editor.DataSourceId is { } id ? editor.GetService<IFeatureLoader>(id) : null;

    bool local;
    event Action? AvailabilityChanged;

    internal void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            local = e.IsLocal;
        });
        p.Overlay("relations.preview", 180, DrawPreview);
        p.On(EditorEvent.DocumentReplaced, e => local = e.IsLocal);
        p.On(EditorEvent.InspectorClearing, _ =>
        {
            memberPreview = null;
            memberRequest?.Cancel();
        });
        void SourceChanged(Editor e)
        {
            local = e.IsLocal;
            memberRequest?.Cancel();
            AvailabilityChanged?.Invoke();
        }
        p.On(EditorEvent.SourceChanged, SourceChanged);
        p.On(EditorEvent.ViewChanged, e =>
        {
            // Resuming downloads on a local file keeps the same provider.
            if (local != e.IsLocal)
                SourceChanged(e);
        });
    }

    internal void RefreshLinks() => AvailabilityChanged?.Invoke();

    IEnumerable<Shape> Shapes(Key key)
    {
        foreach (var feature in Osm.Parts(editor.Doc, [key]))
            if (editor.Doc.Index.Shapes.TryGetValue(feature.Key, out var shape))
                yield return shape;
    }

    internal void ZoomTo(Key key, double maxZoom)
    {
        var points = Shapes(key).SelectMany(shape => shape.Points).ToArray();
        editor.UpdateLayout();
        if (!editor.Camera.Fit(points, editor.MapViewport, Camera.EditingZoom, maxZoom, 0.75))
        {
            _ = editor.Alert("Location unavailable", $"{key} has no loaded geometry.");
            return;
        }
        editor.View();
    }

    readonly Pen previewEdge = new(Theme.Deep, 5);
    readonly Pen previewLine = new(Theme.Mint, 3);

    void DrawPreview(Editor e, DrawingContext dc)
    {
        if (memberPreview is not { } key || e.Camera.Overview)
            return;
        var cam = e.Camera;
        var view = cam.View.Inflate(10 / cam.Scale);
        foreach (var shape in Shapes(key))
        {
            if (!view.Intersects(shape.Box.Inflate(1 / cam.Scale)))
                continue;
            if (shape.Data.Key.Type == Kind.Node)
            {
                var center = cam.Screen(shape.Data.Position);
                dc.DrawEllipse(null, previewEdge, center, 8, 8);
                dc.DrawEllipse(null, previewLine, center, 8, 8);
                continue;
            }
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                g.BeginFigure(cam.Screen(shape.Points[0]), false);
                for (int i = 1; i < shape.Points.Length; i++)
                    g.LineTo(cam.Screen(shape.Points[i]));
                g.EndFigure(false);
            }
            dc.DrawGeometry(null, previewEdge, path);
            dc.DrawGeometry(null, previewLine, path);
        }
    }

    async Task VisitMember(Key target, bool parent, Button link)
    {
        if (!editor.ApplyPendingEdits())
            return;
        memberRequest?.Cancel();
        var doc = editor.Doc;
        if (!parent && !Shapes(target).Any() && target.Id > 0 && Loader is { } loader)
        {
            if (!editor.IsLocal && editor.DataSource?.Online == true)
            {
                if (!await LoadMember(loader, target, link))
                    return;
            }
            else if (doc.Find(target) == null)
            {
                await editor.Alert("Member not loaded", "Resume map downloads to load this member.");
                return;
            }
        }
        if (doc.Find(target) == null)
            return;
        editor.Select(target);
        if (!parent)
            ZoomTo(target, MapDefaults.MaxFitZoom);
    }

    async Task<bool> LoadMember(IFeatureLoader loader, Key target, Button link)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(editor.DocumentLifetime);
        memberRequest = request;
        link.Content = $"Loading {target}…";
        link.IsEnabled = false;
        try
        {
            await loader.LoadAsync(target, request.Token);
            return !request.IsCancellationRequested && editor.ApplyPendingEdits();
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested && editor.DataSource?.Online == true)
                await editor.Alert(
                    $"Could not load {target}",
                    ex is OperationCanceledException ? "The request timed out. Try again." : ex.Message
                );
            return false;
        }
        finally
        {
            if (memberRequest == request)
                memberRequest = null;
        }
    }

    internal Button Link(Key target, bool parent, int index)
    {
        var link = Btn("", null, flat: true);
        void RefreshLink()
        {
            var title = RelationBrowser.Caption(editor.Doc, target);
            link.Content = (parent ? "" : $"{index + 1}. ") + (title.Length > 27 ? title[..25] + "…" : title);
            var loaded = editor.Doc.Find(target) != null;
            link.IsEnabled = loaded || (target.Id > 0 && Loader != null);
            ToolTip.SetTip(
                link,
                loaded ? $"{target} · {title}"
                    : link.IsEnabled ? $"Load {target} and zoom to it"
                    : "This map source cannot load missing members."
            );
        }
        RefreshLink();
        if (editor.Doc.Find(target) == null)
        {
            link.AttachedToVisualTree += (_, _) =>
            {
                RefreshLink();
                AvailabilityChanged += RefreshLink;
            };
            link.DetachedFromVisualTree += (_, _) => AvailabilityChanged -= RefreshLink;
        }
        link.Click += async (_, _) =>
        {
            await VisitMember(target, parent, link);
            RefreshLink();
        };
        link.PointerEntered += (_, _) =>
        {
            memberPreview = target;
            editor.Surface.InvalidateVisual();
        };
        link.PointerExited += (_, _) =>
        {
            memberPreview = null;
            editor.Surface.InvalidateVisual();
        };
        return link;
    }
}
