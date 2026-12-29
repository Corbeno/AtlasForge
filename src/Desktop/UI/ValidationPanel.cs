using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Tracks affected objects and offers a background scan of the loaded map.</summary>
internal sealed class ValidationPanel : IAtlasPlugin
{
    const string DockId = "validation.panel";
    readonly Grid panel = new() { RowDefinitions = new("Auto,*"), Margin = new(14) };
    readonly TextBlock status = T("", 12, Mint, true);
    readonly TextBlock summary = T("", 13, Text, true);
    readonly TextBlock note = T("", 12, Muted);
    readonly StackPanel categories = Col(2);
    readonly Dictionary<string, CategoryView> views = [];
    Editor editor = null!;
    Button scan = null!;
    ValidationResults results = new();
    (PluginEntry Owner, string Id, PluginBuilder.RuleRegistration Item)[] rules = [];

    CancellationTokenSource? scanning;
    string? scope;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            rules = e.plugins.Resolve(p => p.Rules).ToArray();
            Build();
        });
        p.Dock(
            DockId,
            "Validation",
            DockSide.Left,
            _ => panel,
            initiallyVisible: false,
            close: _ => TogglePanel()
        );
        p.Command("validation.toggle", _ => TogglePanel());
        p.CommandAsync("validation.scan", Scan);
        p.Add("validation.review", UiSlot.StatusLeft, _ =>
        {
            var button = Btn("", TogglePanel, tip: "Review issues or validate all loaded data");
            button.Content = status;
            button.MinHeight = 0;
            button.Padding = new(9, 1);
            Refresh();
            return button;
        });
        p.OnDocumentChanged(
            (e, change) =>
            {
                if (results.Update(e.Doc, change, Capture(e)))
                    Refresh();
            }
        );
        p.On(EditorEvent.DocumentReplaced, _ =>
        {
            scanning?.Cancel();
            scanning = null;
            results = new();
            scope = null;
            categories.Children.Clear();
            views.Clear();
            Refresh();
        });
        p.On(EditorEvent.Closed, _ => scanning?.Cancel());
    }

    void Build()
    {
        panel.AttachedToVisualTree += (_, _) => Refresh();
        note.TextWrapping = TextWrapping.Wrap;
        scan = Btn("Validate all loaded data", () => editor.Run("validation.scan"));
        var header = Col(9, scan, note, summary, Rule());
        panel.Children.Add(header);
        var scroll = new ScrollViewer { Content = categories };
        Grid.SetRow(scroll, 1);
        panel.Children.Add(scroll);
    }

    void TogglePanel()
    {
        var show = !editor.IsDockActive(DockId);
        if (!editor.SetDockVisible(DockId, show))
            return;
        Refresh();
    }

    void Refresh()
    {
        status.Text = scanning != null ? "Validating…" : $"Validation ({results.Count:N0})";
        status.Foreground = results.Count > 0 ? Warn : Mint;
        if (!panel.IsAttachedToVisualTree())
            return;
        scan.IsEnabled = rules.Length != 0;
        note.Text =
            scanning != null ? "Checking loaded data…"
            : results.Incomplete ? "Some validation rules failed. Check plugin settings and scan again."
            : scope;
        note.IsVisible = note.Text != null;
        scan.Content = scanning == null ? "Validate all loaded data" : "Cancel scan";
        summary.Text =
            results.Count == 0 && !results.Incomplete
                ? scan.IsEnabled
                    ? "No issues found"
                    : "No validation rules enabled"
                : $"Errors {results.Errors:N0}   ·   Warnings {results.Count - results.Errors:N0}";
        var groups = results.Groups.ToArray();
        var index = 0;
        foreach (var group in groups)
        {
            var category = group.Min!.Category;
            if (!views.TryGetValue(category, out var view))
                views.Add(category, view = new(group.Min!, groups.Length == 1, IssueRow));
            view.Update(group);
            if (categories.Children.Count <= index || categories.Children[index] != view)
            {
                categories.Children.Remove(view);
                categories.Children.Insert(index, view);
            }
            index++;
        }
        while (categories.Children.Count > index)
            categories.Children.RemoveAt(index);
    }

    internal sealed class CategoryView : StackPanel
    {
        readonly TextBlock count = T("", 12, Muted);
        readonly Control arrow = Icon("chevron", Muted, 16);
        ValidationResults.IssueGroup issues = null!;

        public Button Toggle { get; }
        public ItemsControl Rows { get; }

        public CategoryView(OsmIssue first, bool expanded, Func<OsmIssue, Button> row)
        {
            var label = T(first.Category, 13, Text, true);
            label.TextWrapping = TextWrapping.Wrap;
            count.Margin = new(8, 0, 0, 0);
            Rows = new ItemsControl
            {
                IsVisible = expanded,
                ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
                ItemTemplate = new FuncDataTemplate<OsmIssue>(
                    (issue, _) => issue == null ? new Border() : row(issue)
                ),
            };
            Toggle = Btn(
                "",
                () =>
                {
                    Rows.IsVisible = !Rows.IsVisible;
                    RefreshRows();
                },
                flat: true
            );
            Toggle.Padding = new(0, 6, 4, 6);
            Toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
            Toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Toggle.Content = Columns("22,*,Auto", arrow, label, count);
            Children.Add(Toggle);
            Children.Add(Rows);
        }

        public void Update(ValidationResults.IssueGroup group)
        {
            issues = group;
            var severity = group.Min!.Error ? "error" : "warning";
            count.Foreground = group.Min.Error ? Warn : Muted;
            count.Text = $"{group.Count:N0} {severity}{(group.Count == 1 ? "" : "s")}";
            RefreshRows();
        }

        void RefreshRows()
        {
            arrow.RenderTransform = new RotateTransform(Rows.IsVisible ? 0 : -90);
            Rows.ItemsSource = Rows.IsVisible ? issues.Rows : null;
        }
    }

    Func<Document, ValidationBatch>[] Capture(Editor e)
    {
        var factories = new Func<Document, ValidationBatch>[rules.Length];
        for (var i = 0; i < rules.Length; i++)
        {
            var (owner, id, rule) = rules[i];
            var key = "validation/" + id;
            Func<Document, ValidationBatch>? begin = null;
            if (owner.Active)
                owner.Attempt(key, () => begin = rule.Capture(e));
            factories[i] = doc =>
            {
                ValidationBatch? batch = null;
                if (begin == null || !owner.Attempt(key, () => batch = begin(doc)) || batch == null)
                    return new ValidationBatch(_ => []) { Failed = true };
                batch.ReportFailure = error => owner.Fault(key, error);
                return batch;
            };
        }
        return factories;
    }

    async Task Scan(Editor e, CancellationToken token)
    {
        if (scanning != null)
        {
            scanning.Cancel();
            return;
        }
        if (!e.IsDockActive(DockId))
            TogglePanel();
        if (!e.IsDockActive(DockId) || !e.ApplyPendingEdits())
            return;
        if (rules.Length == 0)
            return;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(token);
        scanning = job;
        var captured = Capture(e);

        Refresh();
        try
        {
            if (
                !await e.AnalyzeAsync(
                    (features, cancel) => ValidationResults.Scan(features, cancel, captured),
                    found =>
                    {
                        results = found;
                        scope = $"Checked {e.Doc.Items.Count:N0} objects.";
                    },
                    job.Token
                )
            )
                scope = "Map changed during the scan. Run again to include all loaded data.";
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested)
        {
            if (scanning == job)
                scope = "Scan cancelled. Keeping previous results.";
        }
        catch
        {
            scope = "Scan failed. Keeping previous results.";
            throw;
        }
        finally
        {
            if (scanning == job)
            {
                scanning = null;
                Refresh();
            }
        }
    }

    Button IssueRow(OsmIssue issue)
    {
        var button = Btn("", () => Locate(issue), flat: true);
        var message = T(issue.Message, 13, Muted);
        message.TextWrapping = TextWrapping.Wrap;

        button.Padding = new(22, 6, 4, 9);
        button.Content = Col(3, T(issue.Key.ToString(), 12, Mint, true), message);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    void Locate(OsmIssue issue)
    {
        if (!editor.ApplyPendingEdits() || editor.Doc.Find(issue.Key) == null)
            return;
        // Relations and incomplete ways can lack a shape. Fit whatever parts are available.
        var doc = editor.Doc;
        var selection = results.Selection(issue);
        editor.SelectMany(selection);
        var points = Osm.Parts(doc, selection)
            .SelectMany(part =>
                part.Key.Type == Kind.Node
                    ? [part.Position]
                    : part.Nodes.Select(id => doc.Find(Key.N(id))).OfType<Feature>().Select(n => n.Position)
            )
            .ToArray();
        if (points.Length > 0)
        {
            var box = Shape.Extent(points);
            var cam = editor.Camera;
            if (cam.Overview)
            {
                cam.Zoom = Camera.EditingZoom;
                cam.Center = box.Center;
                editor.View(false);
            }
            editor.UpdateLayout();
            var viewport = editor.MapViewport;
            var scale = Math.Min(
                viewport.Width / Math.Max(1, box.Width),
                viewport.Height / Math.Max(1, box.Height)
            );
            cam.Zoom = Math.Clamp(
                MapDefaults.ReferenceZoom + Math.Log2(scale * 0.6),
                Camera.EditingZoom,
                MapDefaults.MaxFitZoom
            );
            cam.Center =
                box.Center
                + (new Point(cam.Size.Width / 2, cam.Size.Height / 2) - viewport.Center) / cam.Scale;
            editor.View();
        }
        else
        {
            note.Text = $"{issue.Key} has no loaded geometry.";
            note.IsVisible = true;
        }
        editor.Surface.Focus();
    }
}
