#if DEBUG
using System.Diagnostics;

namespace AtlasForge;

partial class Editor
{
    // Exercise real file notifications and GPU readback without touching the user's sources.
    void PrepareShaderTest()
    {
        var source = Map.ShaderDirectory ?? throw new InvalidOperationException("Missing shader directory");
        var scratch = Directory.CreateTempSubdirectory("AtlasForge-shaders-");
        foreach (var path in Directory.EnumerateFiles(source))
            File.Copy(path, Path.Combine(scratch.FullName, Path.GetFileName(path)));
        Map.ShaderDirectory = scratch.FullName;
        var next = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Map.ShaderReloaded += error => next.TrySetResult(error);

        Opened += async (_, _) =>
        {
            try
            {
                Cam.Zoom = 20;
                var doc = new Document();
                doc.Merge(Synthetic(10));
                Replace(doc, "Shader test", false);
                var timeout = TimeSpan.FromSeconds(10);
                var center = Cam.Center;
                if (await next.Task.WaitAsync(timeout) is string initialError)
                    throw new InvalidOperationException(initialError);

                async Task<byte[]> Pixels()
                {
                    var frame = new TaskCompletionSource<byte[]>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    Map.FrameTest = (_, _, error, capture) =>
                    {
                        if (Map.Draws == 0)
                            return;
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
                if (Doc != doc || Cam.Center != center || Map.Revision != revision)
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
