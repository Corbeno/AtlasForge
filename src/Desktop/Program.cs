using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.OpenGL;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace AtlasForge;

static class Program
{
    public static string[] Args = [];

    public static void Log(string msg)
    {
        if (Args.Contains("--smoke") || Args.Contains("--test") || Args.Contains("--test-updater"))
            File.AppendAllText("results.txt", msg + Environment.NewLine);
        Trace.WriteLine(msg);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Args = args;
        try
        {
            if (args.Contains("--test-updater"))
            {
                Checks.VerifyUpdater().GetAwaiter().GetResult();
                return 0;
            }
            if (args.FirstOrDefault() is "--bundle-presets" or "--bundle-brands")
                return PresetStore
                    .Refresh(
                        args[0] == "--bundle-brands" ? PresetStore.Brands : PresetStore.Schema,
                        args.ElementAtOrDefault(1) ?? "latest"
                    )
                    .GetAwaiter()
                    .GetResult();
            if (args.Contains("--test"))
            {
                Checks.Run();
                return 0;
            }
            return AppBuilder
                .Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .With(
                    new Win32PlatformOptions
                    {
                        RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl],
                    }
                )
                .With(
                    new X11PlatformOptions
                    {
                        RenderingMode = [X11RenderingMode.Glx, X11RenderingMode.Egl],
                        GlProfiles =
                        [
                            new(GlProfileType.OpenGL, 4, 0),
                            new(GlProfileType.OpenGL, 3, 3),
                            new(GlProfileType.OpenGLES, 3, 0),
                        ],
                    }
                )
                .LogToTrace()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception e)
        {
            Log(e.ToString());
            Console.Error.WriteLine(e);
            return 1;
        }
    }
}

class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = Program.Args.Contains("--smoke") ? Checks.Smoke() : new Editor();
        }
        base.OnFrameworkInitializationCompleted();
    }
}

static partial class Checks
{
    public static void Run()
    {
        Verify();
        var watch = Stopwatch.StartNew();
        var doc = new Document();
        var data = Program.Args.Length == 1 ? Editor.Synthetic(32).ToList() : Osm.Open(Program.Args[^1]);
        Program.Log($"Read {data.Count} objects in {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        doc.Merge(data);
        Program.Log($"Indexed {doc.Index.Shapes.Count} shapes in {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        var meshes = doc
            .Index.Buckets.AsParallel()
            .Select(k => Mesh.Build(k.Key, k.Value.Values.ToArray()))
            .ToArray();
        Program.Log(
            $"Built {meshes.Length} batches, {meshes.Sum(m => m.Lines.Length)} instances, {meshes.Sum(m => m.Fills.Length) / 3} triangles in {watch.ElapsedMilliseconds} ms"
        );
    }

    public static Window Smoke()
    {
#if DEBUG
        if (Program.Args.Contains("--shaders"))
        {
            var store = new PluginStore(Path.GetTempPath(), defaultsOnly: true);
            store.Entries.Add(new("shader-test", "Shader test", () => new ShaderTestPlugin()));
            return new Editor(store).RunSmoke();
        }
#endif
        return new Editor().RunSmoke();
    }
}
