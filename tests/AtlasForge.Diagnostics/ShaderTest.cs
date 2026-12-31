#if DEBUG
using System.Diagnostics;

namespace AtlasForge;

internal sealed class ShaderTestPlugin : IAtlasPlugin
{
    public int Created;
    public int Released;
    public bool Recovered;

    sealed class Probe(ShaderTestPlugin owner, bool fail) : IRenderPass
    {
        public void Draw(RenderFrame frame)
        {
            if (fail)
                throw new InvalidOperationException("Expected probe failure");
            owner.Recovered = true;
        }

        public void Release(Silk.NET.OpenGLES.GL gl) => owner.Released++;
    }

    public void Configure(PluginBuilder p)
    {
        p.RenderPass("test.retry", 410, () => new Probe(this, ++Created == 1));
        var stripes = new FillPattern(8, 8, (x, _) => x < 4 ? Avalonia.Media.Colors.Magenta : default);
        p.MapStyle("test.stripes", 100, (shape, style) =>
            shape.Data.Get("landuse") == "grass" ? style with { Pattern = stripes } : style
        );
        // Deliberately fail an override so the embedded imagery program must survive.
        p.Shader("imagery", "#error expected invalid override", "void main(){}");
        p.Shader(
            "test.corner",
            "void main(){gl_Position=vec4(gl_VertexID==1?3.0:-1.0,gl_VertexID==2?3.0:-1.0,0.0,1.0);}",
            "out vec4 result; void main(){result=vec4(0.0,1.0,1.0,1.0);}"
        );
        p.RenderPass("test.corner", 400, () => new Corner(), "test.corner");
        p.Tool("test.ruler", new Ruler());
    }

    // An independent tool can use a custom pen without adding a way to the document.
    sealed class Ruler : IEditorTool, IPendingOperation
    {
        public bool IsPending => true;
        public bool CanCommit => false;

        public void Commit() { }

        public void Cancel() { }

        public (Cell Cell, Mesh Mesh)? PreviewMesh { get; private set; }

        public void Input(Editor editor, Avalonia.Interactivity.RoutedEventArgs args) { }

        public void Activate(Editor editor)
        {
            var camera = editor.Camera;
            var cell = Cell.At(camera.Center);
            var a = camera.Center + new Avalonia.Point(-80, 160) / camera.Scale;
            var b = camera.Center + new Avalonia.Point(80, 160) / camera.Scale;
            var shape = new Shape(
                new Feature(new Key(Kind.Way, 0), 0, default, [1, 2]),
                [a, b],
                new Avalonia.Rect(a, b)
            );
            PreviewMesh = (
                cell,
                Mesh.Build(cell, [shape], _ =>
                    default(FeatureStyle) with
                    {
                        Stroke = new PenStyle(0x00ffff, 6),
                    }
                )
            );
        }
    }

    sealed class Corner : IRenderPass
    {
        public void Draw(RenderFrame frame)
        {
            if (!frame.Programs.ContainsKey("imagery"))
                throw new InvalidOperationException("Failed override lost the bundled program");
            var gl = frame.Gl;
            gl.Viewport(0, 0, 4, 4);
            gl.UseProgram(frame.Programs["test.corner"]);
            gl.DrawArrays(Silk.NET.OpenGLES.PrimitiveType.Triangles, 0, 3);
        }
    }
}

partial class SmokeEditor
{
    // Exercise file notifications, GPU readback and error recovery on temporary shader copies.
    void PrepareShaderTest()
    {
        var scratch = Directory.CreateTempSubdirectory("AtlasForge-shaders-");
        foreach (var path in Map.ShaderFiles(false).Values.Concat(Map.ShaderFiles(true).Values).Distinct())
            File.Copy(path, Path.Combine(scratch.FullName, Path.GetFileName(path)));
        Map.ShaderDirectory = scratch.FullName;
        var next = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Map.ShaderReloaded += error => next.TrySetResult(error);

        Opened += async (_, _) =>
        {
            try
            {
                Camera.Zoom = 23;
                var doc = new Document();
                var footprint = Synthetic(1).TakeLast(5).ToArray();
                var origin = footprint[0].Position;
                doc.Merge(
                    footprint.Select(f =>
                        f.Key.Type == Kind.Node ? f with { Position = origin + (f.Position - origin) * 3 } : f
                    )
                );
                Camera.Center = doc.Index.Shapes.Values.Single(s => s.IsArea).Box.Center;
                // A smaller grass strip crosses the right band, including its outline.
                var strip = new[] { new Avalonia.Point(110, -15), new(190, -15), new(190, 15), new(110, 15) }
                    .Select(p => doc.Node(Camera.Center + p / Camera.Scale))
                    .ToArray();
                var grass = doc.Way([.. strip.Select(n => n.Key.Id), strip[0].Key.Id], true) with
                {
                    Tags = new Dictionary<string, string> { ["landuse"] = "grass" },
                };
                doc.Commit([.. strip, grass]);
                // An independently closed clearing is visible before the wood's outer way arrives.
                var corners = new[]
                {
                    new Avalonia.Point(-385, -90),
                    new(-285, -90),
                    new(-285, 90),
                    new(-385, 90),
                };
                // Subdivide each side to exercise edge-tree traversal on the GPU.
                var clearing = Enumerable
                    .Range(0, 128)
                    .Select(i =>
                    {
                        var a = corners[i / 32];
                        var b = corners[(i / 32 + 1) % 4];
                        return a + (b - a) * (i % 32 / 32d);
                    })
                    .Select(p => doc.Node(Camera.Center + p / Camera.Scale))
                    .ToArray();
                var inner = doc.Way([.. clearing.Select(n => n.Key.Id), clearing[0].Key.Id], false);
                var forest = new Feature(
                    new(Kind.Relation, 91),
                    1,
                    default,
                    [],
                    new() { ["type"] = "multipolygon", ["natural"] = "wood" },
                    [new(inner.Key, "inner"), new(new(Kind.Way, 99991), "outer")]
                );
                var start = doc.Node(Camera.Center + new Avalonia.Point(300, -90) / Camera.Scale);
                var tip = doc.Node(Camera.Center + new Avalonia.Point(300, 90) / Camera.Scale);
                var end = doc.Node(Camera.Center + new Avalonia.Point(330, 45) / Camera.Scale);
                var fragment = doc.Way([start.Key.Id, tip.Key.Id, end.Key.Id], false);
                forest = forest with { Members = forest.Members.Add(new(fragment.Key, "inner")) };
                doc.Merge([.. clearing, inner, forest, start, tip, end, fragment]);
                var pathStart = doc.Node(Camera.Center + new Avalonia.Point(-120, -160) / Camera.Scale);
                var pathEnd = doc.Node(Camera.Center + new Avalonia.Point(-41, -160) / Camera.Scale);
                var pathWay = doc.Way([pathStart.Key.Id, pathEnd.Key.Id], false) with
                {
                    Tags = new Dictionary<string, string> { { "highway", "footway" } },
                };
                doc.Merge([pathStart, pathEnd, pathWay]);
                Replace(doc, "Shader test", false);
                var timeout = TimeSpan.FromSeconds(10);
                var center = Camera.Center;
                if (await next.Task.WaitAsync(timeout) is string initialError)
                    throw new InvalidOperationException(initialError);

                int width = 0;
                int height = 0;
                async Task<byte[]> Pixels()
                {
                    var frame = new TaskCompletionSource<byte[]>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    Map.FrameTest = (w, h, error, capture) =>
                    {
                        if (Map.Draws == 0)
                            return;
                        width = w;
                        height = h;
                        Map.FrameTest = null;
                        if (error != 0)
                            frame.TrySetException(new Exception($"OpenGL error {error}"));
                        else
                            frame.TrySetResult(capture());
                    };
                    Map.RequestNextFrameRendering();
                    return await frame.Task.WaitAsync(timeout);
                }

                // Meshes publish incrementally. Wait for the complete fixture before sampling.
                var expected = doc.Index.Cells.Count();
                var load = Stopwatch.StartNew();
                while (Map.Scene.Count < expected && load.Elapsed < timeout)
                    await Task.Delay(10);
                if (Map.Scene.Count < expected)
                    throw new TimeoutException("Shader test scene is incomplete");
                var before = await Pixels();
                if (!before.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 255, 255, 255 }))
                    throw new Exception("Plugin shader did not draw the cyan corner");
                Program.Log("Custom plugin shader readback passed.");
                var probe = Required<ShaderTestPlugin>();
                if (
                    probe.Created != 1
                    || !PluginFaults.Any(f => f.Contribution == "render/test.retry" && f.Suspended)
                )
                    throw new Exception("Failing pass was not isolated.");
                RetryPlugin("shader-test");
                await Pixels();
                if (!probe.Recovered || probe.Created != 2 || probe.Released != 1)
                    throw new Exception("Retry did not recreate and release the failed pass.");
                Program.Log("Render pass retry and release passed.");
                // At zoom 23 the building spans 326 by 207 pixels. Its inner edge is at x = ±99.
                // ReadPixels starts at the bottom of the viewport.
                uint Sample(byte[] frame, double dx, double dy = 0)
                {
                    var x = (int)(width * (0.5 + dx / Camera.Size.Width));
                    var y = (int)(height * (0.5 - dy / Camera.Size.Height));
                    return BitConverter.ToUInt32(frame, 4 * (y * width + x));
                }
                var stripe = Enumerable.Range(168, 18).Select(x => Sample(before, x)).ToHashSet();
                if (!stripe.Contains(0xffff00ffu) || stripe.Count < 2)
                    throw new Exception("The custom grass pattern did not repeat over the fill");
                Program.Log("Plugin fill pattern readback passed.");
                var band = Sample(before, 120);
                if (
                    band != Sample(before, -120)
                    || band != Sample(before, 110)
                    || band == Sample(before, 175)
                )
                    throw new Exception("Building band must cover both grass fill and outline");
                if (
                    band == Sample(before, 210)
                    || Sample(before, 0) != Sample(before, 210)
                    || Sample(before, -96) == band
                    || Sample(before, -102) != band
                )
                    throw new Exception("Expected a filled inner band and a clear building center");
                var clear = Sample(before, 0);
                if (
                    Sample(before, 280) == clear
                    || Sample(before, 320) != clear
                    || Sample(before, 260) == clear
                    || Sample(before, 225) != clear
                )
                    throw new Exception("Expected a one-sided ribbon on the open member");
                Program.Log("Open member ribbon readback passed.");
                // Both edges project onto the tip. The outside arc spans both sides of x = 300.
                if (
                    Sample(before, 320, 120) == clear
                    || Sample(before, 280, 120) == clear
                    || Sample(before, 320, 160) != clear
                    || Sample(before, 310, 60) != clear
                )
                    throw new Exception("Expected a rounded ribbon around the sharp tip");
                Program.Log("Sharp ribbon join readback passed.");
                var wood = new HashSet<uint>();
                for (int dy = -24; dy <= 24; dy++)
                for (int dx = -280; dx <= -226; dx++)
                    wood.Add(Sample(before, dx, dy));
                if (
                    wood.Count < 3
                    || wood.Contains(clear)
                    || Sample(before, -335) != clear
                    || Sample(before, -210) != clear
                )
                    throw new Exception("Expected patterned woodland only outside the loaded inner ring");
                Program.Log("Partial woodland tree pattern and clearing readback passed.");
                // The left inner edge must include at least one partially covered pixel.
                bool blended = false;
                for (double dx = -102; dx < -96; dx += 0.125)
                {
                    var pixel = Sample(before, dx);
                    if (pixel != clear && pixel != band)
                        blended = true;
                }
                if (!blended)
                    throw new Exception("Expected an antialiased inner edge");
                var route = new Feature(
                    new(Kind.Relation, 92),
                    1,
                    default,
                    [],
                    new() { ["type"] = "route" },
                    [new(fragment.Key, "")]
                );
                doc.Merge([route]);
                var routed = await Pixels();
                if (Sample(routed, 300) == Sample(before, 300) || Sample(routed, 305) != Sample(before, 305))
                    throw new Exception("Expected a six-pixel route over its member way");
                Camera.Center += new Avalonia.Point(12 / Camera.Scale, 0);
                if (Sample(await Pixels(), 288) != Sample(routed, 300))
                    throw new Exception("Route did not follow the map");
                Camera.Center = center;
                doc.Commit([], route);
                if (Sample(await Pixels(), 300) != Sample(before, 300))
                    throw new Exception("Deleted route still visible");
                Program.Log("Route width, panning and removal readback passed.");
                Camera.Zoom = 22;
                if (Sample(await Pixels(), 0) != band)
                    throw new Exception("Expected the smaller building to be completely filled");
                Camera.Zoom = 23;
                Program.Log("Area band and small building fill readback passed.");
                Run("Way");
                var middle = Camera.Screen(center);
                Click(middle + new Avalonia.Point(-80, 160));
                Click(middle + new Avalonia.Point(0, 160));
                HoverAt(middle + new Avalonia.Point(80, 160));
                var draft = await Pixels();
                if (
                    Sample(draft, -40, 160) == Sample(before, -40, 160)
                    || Sample(draft, 40, 160) != Sample(draft, -40, 160)
                )
                    throw new Exception("Placed and pointer segments must share the untagged stroke");
                CancelTool();
                if (Sample(await Pixels(), 40, 160) != Sample(before, 40, 160))
                    throw new Exception("Cancelled stroke is still visible");
                Select(pathWay.Key);
                Run("Continue");
                Click(middle + new Avalonia.Point(16, -160));
                HoverAt(middle + new Avalonia.Point(90, -160));
                var continued = await Pixels();
                // Sample ink and gaps at equal phases, ten dash periods apart.
                foreach (var x in new[] { -117, -111, -93, -87, -69, -63 })
                    if (Sample(before, x, -160) != Sample(continued, x + 120, -160))
                        throw new Exception("Continued footway changed its dash pattern");
                CancelTool();
                ActivateTool("test.ruler");
                if (Sample(await Pixels(), 0, 160) != 0xffffff00u)
                    throw new Exception("Custom ruler stroke was not drawn");
                FinishTool();
                Program.Log("Untagged draft, continued footway, cancellation and ruler strokes passed.");
                Select(footprint.Single(f => f.Key.Type == Kind.Way).Key);
                HoverAt(middle);
                Run("Move");
                HoverAt(middle + new Avalonia.Point(55, 0));
                var moving = await Pixels();
                for (int i = 0; i < 30 && Sample(moving, -120) != clear; i++)
                    moving = await Pixels();
                if (
                    Sample(moving, -120) != clear
                    || Sample(moving, -75) != band
                    || Sample(moving, 175) != band
                )
                    throw new Exception("Moving the building lost its map fill");
                HoverAt(middle + new Avalonia.Point(-55, 0));
                var shifted = await Pixels();
                if (Sample(shifted, -75) != clear || Sample(shifted, 75) != band)
                    throw new Exception("Moving the building left a stale fill");
                CancelTool();
                var restored = await Pixels();
                for (int i = 0; i < 30 && Sample(restored, -120) != band; i++)
                    restored = await Pixels();
                if (Sample(restored, -120) != band || Sample(restored, -75) != clear)
                    throw new Exception("Cancelled move left a preview behind");
                Program.Log("Moving building fill and cancellation readback passed.");
                var revision = Map.Revision;
                var file = Path.Combine(scratch.FullName, "line.frag");
                var original = File.ReadAllText(file);
                var clock = Stopwatch.StartNew();
                next = new(TaskCreationOptions.RunContinuationsAsynchronously);
                File.WriteAllText(
                    file + ".tmp",
                    original.Replace("result = paint *", "result = vec4(1.0, 0.0, 1.0, 1.0) *")
                );
                File.Move(file + ".tmp", file, true);
                if (await next.Task.WaitAsync(timeout) is string changeError)
                    throw new InvalidOperationException(changeError);
                var changed = await Pixels();
                if (before.SequenceEqual(changed))
                    throw new Exception("No visible shader change");
                Program.Log($"Shader change visible after {clock.ElapsedMilliseconds} ms");

                next = new(TaskCreationOptions.RunContinuationsAsynchronously);
                File.WriteAllText(file, original + "\n#error expected test error\n");
                var message = await next.Task.WaitAsync(timeout);
                if (
                    message == null
                    || !message.Contains("line.frag")
                    || !(await Pixels()).SequenceEqual(changed)
                )
                    throw new Exception("Invalid shader did not preserve the last good frame");

                next = new(TaskCreationOptions.RunContinuationsAsynchronously);
                File.WriteAllText(file, original);
                if (await next.Task.WaitAsync(timeout) != null || !(await Pixels()).SequenceEqual(before))
                    throw new Exception("Corrected shader did not restore the original frame");
                if (Doc != doc || Camera.Center != center || Map.Revision != revision)
                    throw new Exception("Reload changed the editor state or meshes");
                Program.Log("Live shader swap, error fallback and recovery passed.");
            }
            catch (Exception ex)
            {
                Program.Log($"Shader check failed: {ex}");
                throw;
            }
            finally
            {
                closing = true;
                Close();
                foreach (var file in scratch.GetFiles())
                    file.Delete();
                scratch.Delete();
            }
        };
    }
}
#endif
