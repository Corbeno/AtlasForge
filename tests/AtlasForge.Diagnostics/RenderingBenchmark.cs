using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Silk.NET.OpenGLES;

namespace AtlasForge;

partial class SmokeEditor
{
    // Anchor the sweep at a real vertex so even a very long way stays in view.
    // Use --select-way=<id> and/or --hover-way=<id> with an offline extract.
    void PrepareWayInteraction()
    {
        foreach (var arg in Program.Args)
        {
            bool select = arg.StartsWith("--select-way=", StringComparison.Ordinal);
            if (!select && !arg.StartsWith("--hover-way=", StringComparison.Ordinal))
                continue;
            var key = new Key(
                Kind.Way,
                long.Parse(arg.AsSpan(arg.IndexOf('=') + 1), CultureInfo.InvariantCulture)
            );
            var shape = Doc.Index.Shapes[key];
            if (select)
                Select(key);
            else
                Hover = shape;
            Camera.Center = shape.Points[shape.Points.Length / 2];
            Camera.Zoom = 21;
            View();
            Program.Log($"{arg} with {shape.Points.Length} vertices at zoom {Camera.Zoom}");
        }
    }

    Document LoadScene(bool online, bool stress, bool benchmark, string? extract)
    {
        var d = new Document();
        var sw = Stopwatch.StartNew();
        Camera.Zoom = 17.6;
        if (benchmark && Program.Args.Contains("--large-area"))
        {
            // The whole viewport lies inside this polygon, well away from the
            // ribbon. A fragment should reject distant branches without reading every edge.
            const int count = 1600;
            Camera.Center = Mercator.Project(0, 0);
            var nodes = Enumerable
                .Range(0, count)
                .Select(i =>
                {
                    var angle = i * Math.Tau / count;
                    var point = new Point(Math.Cos(angle), Math.Sin(angle)) * (1600 / Camera.Scale);
                    return d.Node(Camera.Center + point);
                })
                .ToArray();
            var way = d.Way([.. nodes.Select(n => n.Key.Id), nodes[0].Key.Id], true);
            d.Merge([.. nodes, way]);
            Program.Log($"Large area benchmark · {count} edges around the viewport");
            return d;
        }
        if (extract != null)
        {
            d.Merge(Osm.Open(extract));
            using var reader = System.Xml.XmlReader.Create(extract);
            if (!reader.ReadToFollowing("bounds"))
                throw new InvalidDataException("Benchmark extract needs OSM bounds.");
            double Read(string name) => System.Xml.XmlConvert.ToDouble(reader.GetAttribute(name)!);
            Camera.Center = Mercator.Project(
                (Read("minlat") + Read("maxlat")) / 2,
                (Read("minlon") + Read("maxlon")) / 2
            );
        }
        else if (online)
            Camera.Center = Mercator.Project(48.8583, 2.2945);
        else
            d.Merge(Synthetic(stress ? 160 : 32));
        Program.Log($"Loaded and indexed {d.Items.Count:N0} objects in {sw.ElapsedMilliseconds} ms");
        if (benchmark && extract == null)
        {
            d.Merge(BenchmarkFeatures(Program.Args.Contains("--dense")));
            d.Snapshot(true);
            sw.Restart();
            for (int i = 0; i < 100; i++)
                if (d.Snapshot(true).Length != 100)
                    throw new InvalidOperationException("Incorrect export queue");
            Program.Log($"100 change snapshots in {sw.Elapsed.TotalMilliseconds:F3} ms");
        }
        return d;
    }

    // Dense points exercise adaptive thinning independently of building corners.
    static IEnumerable<Feature> BenchmarkFeatures(bool dense)
    {
        long id = 1_000_000;
        var center = new Point(Mercator.World / 2, Mercator.World / 2);
        for (int i = -160; i < 160; i++)
        for (int j = -90; j < 90; j++)
            yield return new(
                Key.N(++id),
                1,
                center + new Point(i, j),
                [],
                dense && i % 4 == 0 && j % 4 == 0
                    ? new() { ["amenity"] = i % 8 == 0 ? "cafe" : "bench", ["name"] = $"Place {id}" }
                    : null,
                action: id <= 1_000_100 ? "modify" : null
            );
        var way = new Key(Kind.Way, ++id);
        yield return new(
            way,
            1,
            default,
            [1_000_001, 1_028_891, 1_057_500],
            new() { ["highway"] = "service" }
        );
        yield return new(
            new Key(Kind.Relation, ++id),
            1,
            default,
            [],
            new() { ["type"] = "route" },
            [new(way, "")]
        );
    }

    Dictionary<string, int> MeasurePasses()
    {
        const string prefix = "--compare-fill=";
        if (Program.Args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal)) is { } arg)
        {
            if (Program.Args.Contains("--imagery"))
                throw new ArgumentException("A fill comparison needs a clear background.");
            fillComparison = new FillComparison(Map.Pipeline, arg[prefix.Length..]);
        }
        var draws = new Dictionary<string, int>();
        foreach (var (id, step) in Map.Pipeline.Passes.ToArray())
            Map.Pipeline.Passes[id] = step with
            {
                Create = () =>
                    new MeasuredPass(
                        step.Create(),
                        count => draws[id] = count,
                        id == "fill" ? fillComparison : null
                    ),
            };
        return draws;
    }

    FillComparison? fillComparison;

    // Compare both fragments on the very same meshes and draw order. Separate runs
    // can place overlapping features differently as mesh workers finish. Run timings
    // separately: this mode also draws the reference and reads back both results.
    sealed class FillComparison
    {
        const string Reference = "diagnostics.reference";
        int frames;
        int compared;
        int differences;
        byte[] expected = [];
        byte[] actual = [];

        public FillComparison(RenderPipeline pipeline, string path)
        {
            var source = pipeline.Shaders["fill"][^1];
            pipeline.Shaders[Reference] =
            [
                source with
                {
                    Fragment = File.ReadAllText(path),
                    DebugDirectory = null,
                },
            ];
            var step = pipeline.Passes["fill"];
            pipeline.Passes["fill"] = step with { Shaders = [.. step.Shaders, Reference] };
        }

        public unsafe void Draw(IRenderPass pass, RenderFrame frame)
        {
            if (frames++ % 11 != 0)
            {
                pass.Draw(frame);
                return;
            }
            var gl = frame.Gl;
            void Read(ref byte[] pixels)
            {
                Array.Resize(ref pixels, frame.Width * frame.Height * 4);
                fixed (byte* data = pixels)
                    gl.ReadPixels(
                        0,
                        0,
                        (uint)frame.Width,
                        (uint)frame.Height,
                        PixelFormat.Rgba,
                        PixelType.UnsignedByte,
                        data
                    );
            }
            var programs = new Dictionary<string, uint>(frame.Programs)
            {
                ["fill"] = frame.Programs[Reference],
            };
            int before = frame.Map.Draws;
            pass.Draw(frame with { Programs = programs });
            Read(ref expected);
            gl.Clear(ClearBufferMask.ColorBufferBit);
            frame.Map.Draws = before;
            pass.Draw(frame);
            Read(ref actual);
            if (frame.Map.Draws == before)
                return;
            compared++;
            if (!actual.AsSpan().SequenceEqual(expected))
                differences++;
        }

        public void Report()
        {
            Program.Log($"Compared {compared} fill frames, {differences} differing frames.");
            if (compared == 0 || differences != 0)
                throw new InvalidOperationException("Fill comparison failed.");
        }
    }

    sealed class MeasuredPass(IRenderPass pass, Action<int> report, FillComparison? comparison) : IRenderPass
    {
        public void Draw(RenderFrame frame)
        {
            var before = frame.Map.Draws;
            if (comparison == null)
                pass.Draw(frame);
            else
                comparison.Draw(pass, frame);
            report(frame.Map.Draws - before);
        }

        public void Release(GL gl) => pass.Release(gl);

        public void ContextLost() => pass.ContextLost();
    }

    // Measure command recording separately from the compositor. Skipping a callback
    // also removes its rasterization cost without changing the map's GL passes.
    Action ProfileOverlays()
    {
        const string prefix = "--skip-overlay=";
        var skipped = Program
            .Args.Where(a => a.StartsWith(prefix, StringComparison.Ordinal))
            .Select(a => a[prefix.Length..])
            .ToHashSet();
        var layers = plugins
            .Resolve(p => p.Overlays)
            .OrderBy(x => x.Item.Order)
            .Select(x => (x.Id, x.Item.Draw, Times: new List<double>(), Bytes: new List<long>()))
            .ToArray();
        foreach (var id in skipped)
            if (!layers.Any(l => l.Id == id))
                throw new ArgumentException($"Unknown overlay {id}");
        Surface.Draw = dc =>
        {
            foreach (var layer in Layers)
                layer.Draw(dc);
            foreach (var layer in layers)
            {
                if (skipped.Contains(layer.Id))
                    continue;
                long start = Stopwatch.GetTimestamp();
                long before = GC.GetAllocatedBytesForCurrentThread();
                layer.Draw(this, dc);
                layer.Bytes.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                layer.Times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        };
        return () =>
        {
            foreach (var (id, _, times, bytes) in layers)
            {
                times.Sort();
                bytes.Sort();
                Program.Log(
                    times.Count == 0
                        ? $"{id} skipped"
                        : $"{id} recording p50/p95 {times[times.Count / 2]:F3}/{times[times.Count * 95 / 100]:F3} ms, peak {times[^1]:F3} ms, allocated median/total {bytes[bytes.Count / 2]}/{bytes.Sum()} bytes"
                );
            }
        };
    }

    // Keep each interval together until reporting. Sorting individual measurements
    // while collecting would lose the CPU and GC times associated with a slow frame.
    sealed class FrameSamples(bool sweep, bool longPan, int sweepRadius)
    {
        readonly record struct Sample(double Interval, double MapMs, double CpuMs, double PauseMs);

        const int StepsPerCycle = 60;
        readonly Sample[] frames = new Sample[sweep ? StepsPerCycle * (longPan ? 20 : 4) : 100];
        readonly int[] collections = new int[GC.MaxGeneration + 1];
        TimeSpan startup;
        TimeSpan startupPause;
        long startBytes;
        long startThreadBytes;
        long allocated;
        long threadAllocated;
        GCMemoryInfo info;

        int count;
        long last;
        long lastFrame;
        TimeSpan lastPause;

        internal bool Record(MapRenderer map)
        {
            if (map.FrameCount <= lastFrame)
                throw new InvalidOperationException("Expected a new map frame.");
            lastFrame = map.FrameCount;
            long now = Stopwatch.GetTimestamp();
            var pause = GC.GetTotalPauseDuration();
            if (last == 0)
                BeginCapture(now, pause);
            else
                frames[count++] = new(
                    Stopwatch.GetElapsedTime(last, now).TotalMilliseconds,
                    Stopwatch.GetElapsedTime(map.FrameStart, now).TotalMilliseconds,
                    map.CpuMs,
                    (pause - lastPause).TotalMilliseconds
                );
            last = now;
            lastPause = pause;
            if (count != frames.Length)
                return false;
            EndCapture();
            return true;
        }

        void BeginCapture(long now, TimeSpan pause)
        {
            startup = Stopwatch.GetElapsedTime(Program.Started, now);
            startupPause = pause;
            for (int generation = 0; generation < collections.Length; generation++)
                collections[generation] = GC.CollectionCount(generation);
            startBytes = GC.GetTotalAllocatedBytes();
            startThreadBytes = GC.GetAllocatedBytesForCurrentThread();
        }

        void EndCapture()
        {
            allocated = GC.GetTotalAllocatedBytes() - startBytes;
            threadAllocated = GC.GetAllocatedBytesForCurrentThread() - startThreadBytes;
            for (int generation = 0; generation < collections.Length; generation++)
                collections[generation] = GC.CollectionCount(generation) - collections[generation];
            info = GC.GetGCMemoryInfo();
        }

        internal Point NextPan(double scale)
        {
            static double SweepX(int step) => Math.Sin(step * Math.PI / (StepsPerCycle / 2));
            return sweep
                ? new Point(sweepRadius * (SweepX(count + 1) - SweepX(count)), 0) / scale
                : new Point(Math.Sin(count * 0.1) * 1.5, 0.2);
        }

        void ReportMemory()
        {
            Program.Log(
                $"Sample start {startup.TotalMilliseconds:F1} ms from Main, GC {startupPause.TotalMilliseconds:F2} ms, allocated {startBytes:N0} bytes"
            );
            using var proc = Process.GetCurrentProcess();
            Program.Log(
                $"Server GC {System.Runtime.GCSettings.IsServerGC}, peak RSS {proc.PeakWorkingSet64 / 1048576} MiB, heap {info.HeapSizeBytes / 1048576} MiB"
            );
            Program.Log(
                $"Allocated {allocated:N0} bytes ({allocated / count:N0}/frame, {threadAllocated / count:N0} on frame thread), collections {string.Join("/", collections)}"
            );
            if (collections[0] > 0)
                Program.Log(
                    $"Last GC gen {info.Generation}, promoted {info.PromotedBytes:N0} bytes, heap {info.HeapSizeBytes:N0}, compacted {info.Compacted}, concurrent {info.Concurrent}"
                );
        }

        void ReportStalls(double[] intervals)
        {
            var peak = Array.IndexOf(intervals, intervals.Max());
            var slow = frames[peak];
            var gc = frames.MaxBy(f => f.PauseMs);
            Program.Log(
                $"Peak interval #{peak} map {slow.MapMs:F2} ms, CPU {slow.CpuMs:F2} ms, GC {slow.PauseMs:F2} ms. "
                    + $"Peak GC #{Array.IndexOf(frames, gc)} {gc.PauseMs:F2} ms, total {frames.Sum(f => f.PauseMs):F2} ms"
            );
            Program.Log(
                $"First 10 intervals max {intervals.Take(10).Max():F2} ms, later max {intervals.Skip(10).Max():F2} ms, "
                    + $"over 16.67/33.33 ms {intervals.Count(t => t > 16.67)}/{intervals.Count(t => t > 33.33)} of {count}"
            );
            File.WriteAllLines(
                "intervals.csv",
                intervals.Select(t => t.ToString("F3", CultureInfo.InvariantCulture))
            );
        }

        internal void Report(MapRenderer map, int w, int h, uint error, Dictionary<string, int>? draws)
        {
            var intervals = frames.Select(f => f.Interval).ToArray();
            if (draws != null)
            {
                ReportMemory();
                ReportStalls(intervals);
                Program.Log(
                    $"Center {map.Camera.Center}, draws "
                        + string.Join(", ", draws.Select(pair => $"{pair.Key}={pair.Value}"))
                );
            }
            Array.Sort(intervals);
            var cpu = frames.Select(f => f.CpuMs).Order().ToArray();
            var times = frames.Select(f => f.MapMs).Order().ToArray();
            int median = count / 2;
            int tail = count * 95 / 100;
            Program.Log($"Map CPU p50/p95 {cpu[median]:F3}/{cpu[tail]:F3} ms");
            Program.Log(
                $"Frame {w}x{h} {map.Draws} draws, {map.Visible} chunks, GL error {error}, "
                    + $"map p50/p95 {times[median]:F2}/{times[tail]:F2} ms, frame intervals {intervals[median]:F2}/{intervals[tail]:F2} ms"
            );
        }
    }
}
