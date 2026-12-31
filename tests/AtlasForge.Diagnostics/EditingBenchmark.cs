using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AtlasForge;

partial class SmokeEditor
{
    // One cell makes the first frame after publication unambiguously the completed edit.
    async Task MeasureEditing()
    {
        var old = await JoinBenchmark();
        Replace(new Document(), "Empty", false);
        await Task.Delay(300);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Program.Log(
            $"Managed heap after replacement {GC.GetTotalMemory(true):N0} bytes, previous document alive {old.IsAlive}"
        );
        if (!Program.Args.Contains("--imports"))
        {
            var windows = new[] { await OpenAndClose(), await OpenAndClose() };
            await Task.Delay(300);
            Program.Log(
                $"Managed heap after two extra windows closed {GC.GetTotalMemory(true):N0} bytes, windows alive {windows.Count(w => w.IsAlive)}"
            );
        }
        closing = true;
        Close();
    }

    static async Task<WeakReference> OpenAndClose()
    {
        var window = new Editor(new PluginStore(PluginHost.DataRoot, defaultsOnly: true))
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            Position = new(-7000, -7000),
            WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.Manual,
        };
        window.FindPlugin<LivePlugin>()!.Downloads.Live = false;
        window.Show();
        await window.FindPlugin<PresetsPlugin>()!.Published;
        window.Close();
        return new WeakReference(window);
    }

    async Task<WeakReference> JoinBenchmark()
    {
        const int count = 1000;
        var center = Cell.At(Mercator.Project(0, 0)).Origin + new Point(Cell.Span / 2, Cell.Span / 2);
        var keys = Enumerable.Range(1, count).Select(i => new Key(Kind.Way, i)).ToArray();
        var watch = Stopwatch.StartNew();
        var document = await LoadDocumentAsync(
            (doc, _) =>
            {
                var nodes = Enumerable
                    .Range(1, count + 1)
                    .Select(i => new Feature(Key.N(i), 1, center + new Point((i - 500) * 0.1, i % 2), []));
                doc.Merge(nodes.Concat(keys.Select(k => new Feature(k, 1, default, [k.Id, k.Id + 1]))));
            }
        );
        Camera.Center = center;
        Camera.Zoom = 18;
        var revision = Map.Revision;
        Replace(document, "Editing benchmark", false);
        await Presented(revision + 1);
        Program.Log($"Load through first populated frame {watch.Elapsed.TotalMilliseconds:F2} ms");
        watch.Restart();
        SelectMany(keys);
        UpdateLayout();
        Program.Log($"Selection through inspector layout {watch.Elapsed.TotalMilliseconds:F2} ms");
        for (int pass = 0; pass < 2; pass++)
        {
            watch.Restart();
            OpenFeatureMenu();
            var opened = watch.Elapsed.TotalMilliseconds;
            var menu = featureMenu ?? throw new InvalidOperationException("Expected selection menu");
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            menu.UpdateLayout();
            var layout = watch.Elapsed.TotalMilliseconds;
            using (var image = new RenderTargetBitmap(PixelSize.FromSize(menu.Bounds.Size, 1)))
                image.Render(menu);
            Program.Log(
                $"Menu {pass + 1} through offscreen paint for {count} ways {watch.Elapsed.TotalMilliseconds:F2} ms"
            );
            menu.Close();
            Program.Log($"Open {opened:F2} ms, dispatcher and layout {layout - opened:F2} ms");
        }
        revision = Map.Revision;
        watch.Restart();
        await RunAsync("Combine");
        var committed = watch.Elapsed.TotalMilliseconds;
        if (document.UndoCount != 1 || Selection.Count != 1)
            throw new InvalidOperationException("Join did not commit.");
        await Presented(revision);
        Program.Log($"Join through rendered frame {watch.Elapsed.TotalMilliseconds:F2} ms");
        Program.Log($"Join through commit {committed:F2} ms");
        var bytes = Map.Scene.Values.Sum(mesh =>
            mesh.Fills.LongLength * System.Runtime.CompilerServices.Unsafe.SizeOf<Fill>()
            + mesh.Lines.LongLength * System.Runtime.CompilerServices.Unsafe.SizeOf<Stroke>()
            + mesh.Starts.LongLength * sizeof(int)
        );
        Program.Log(
            $"Resident mesh vertex and offset arrays {bytes:N0} bytes, managed heap {GC.GetTotalMemory(true):N0} bytes"
        );
        return new WeakReference(document);

        async Task Presented(long previous)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Map.FrameTest = (_, _, error, _) =>
            {
                if (Map.Revision <= previous || Map.Scene.Count == 0)
                    return;
                if (error != 0)
                    done.TrySetException(new InvalidOperationException($"GL error {error}"));
                else
                    done.TrySetResult();
            };
            Map.RequestNextFrameRendering();
            try
            {
                await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                Map.FrameTest = null;
            }
        }
    }
}
