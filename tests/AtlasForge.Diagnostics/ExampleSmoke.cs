using Avalonia;

namespace AtlasForge;

partial class SmokeEditor
{
    async Task CheckExamples()
    {
        var doc = new Document();
        var key = Key.N(1);
        Camera.Center = Mercator.Project(0, 0);
        Camera.Zoom = 18;
        var original = Camera.Center + new Point(8, 8);
        doc.Merge([new Feature(key, 1, original, [])]);
        Replace(doc, "SDK examples", false);
        Select(key);
        await RunAsync("example.center");
        if (doc.Find(key)?.Position != Camera.Center || doc.UndoCount != 1)
            throw new InvalidOperationException("Center command failed.");
        var point = Camera.Screen(Camera.Center);
        if (PickOverlay(point) != key || PickOverlay(point + new Point(30, 0)) != null)
            throw new InvalidOperationException("Halo pick failed.");
        var frame = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Map.FrameTest = (_, _, error, capture) =>
        {
            Map.FrameTest = null;
            if (error != 0)
                frame.TrySetException(new InvalidOperationException($"GL error {error}"));
            else
                frame.TrySetResult(capture());
        };
        Map.RequestNextFrameRendering();
        var pixels = await frame.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (!pixels.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 255, 255, 255 }))
            throw new InvalidOperationException("Missing reference grid.");
        Program.Log("SDK examples passed geometry, picking and GL readback.");
        closing = true;
        Close();
    }
}
