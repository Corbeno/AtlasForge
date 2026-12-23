#if DEBUG
using System.Diagnostics;

namespace AtlasForge;

internal sealed class ShaderTestPlugin : IAtlasPlugin
{
    public void Configure(PluginBuilder p)
    {
        // Deliberately fail an override so the embedded imagery program must survive.
        p.Shader("imagery", "#error expected invalid override", "void main(){}");
        p.Shader(
            "test.corner",
            "void main(){gl_Position=vec4(gl_VertexID==1?3.0:-1.0,gl_VertexID==2?3.0:-1.0,0.0,1.0);}",
            "out vec4 result; void main(){result=vec4(0.0,1.0,1.0,1.0);}"
        );
        p.RenderPass("test.corner", 400, () => new Corner(), "test.corner");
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
    // Exercise real file notifications and GPU readback without touching the user's sources.
    /// <summary>Uses temporary shader files to check GPU reloads and recovery from compilation errors.</summary>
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

                var before = await Pixels();
                if (!before.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 255, 255, 255 }))
                    throw new Exception("Plugin shader did not draw the cyan corner");
                Program.Log("Custom plugin shader readback passed.");
                // At zoom 23 the building spans 326 by 207 pixels. Its inner edge is at x = ±99.
                uint Sample(byte[] frame, double dx) =>
                    BitConverter.ToUInt32(
                        frame,
                        4 * ((height / 2) * width + (int)(width * (0.5 + dx / Camera.Size.Width)))
                    );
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
                // The left inner edge must include at least one partially covered pixel.
                var clear = Sample(before, 0);
                bool blended = false;
                for (double dx = -102; dx < -96; dx += 0.125)
                {
                    var pixel = Sample(before, dx);
                    if (pixel != clear && pixel != band)
                        blended = true;
                }
                if (!blended)
                    throw new Exception("Expected an antialiased inner edge");
                Camera.Zoom = 22;
                if (Sample(await Pixels(), 0) != band)
                    throw new Exception("Expected the smaller building to be completely filled");
                Camera.Zoom = 23;
                Program.Log("Area band and small building fill readback passed.");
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
