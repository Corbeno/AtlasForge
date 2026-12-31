using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.OpenGL;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AtlasForge;

static class Program
{
    public static string[] Args = [];
    internal static long Started { get; private set; }

    public static void Log(string msg)
    {
        if (Args.Contains("--smoke") || Args.Contains("--test") || Args.Contains("--test-updater"))
            File.AppendAllText("results.txt", msg + Environment.NewLine);
        Trace.WriteLine(msg);
    }

    static int PluginCommand(string[] args)
    {
        if (args.Length < 3)
            throw new ArgumentException("Usage: --plugin ID COMMAND [arguments]");
        var root = PluginHost.DataRoot;
        var store = new PluginStore(root);
        var registry = new PluginRegistry();
        registry.Start(store.Entries, root, args.Contains("--safe-mode"), args[1]);
        using var cancel = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            cancel.Cancel();
        }
        Console.CancelKeyPress += Cancel;
        try
        {
            return registry.RunCli(args[1], args[2], args[3..], cancel.Token).GetAwaiter().GetResult();
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Started = Stopwatch.GetTimestamp();
        Args = args;
        PluginHost.Initialize(args, Log);
        if (!args.Contains("--imports") && args.Any(a => a is "--smoke" or "--test" or "--test-updater"))
            System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += BundledPlugins.ResolveDiagnostic;
        try
        {
            if (args.FirstOrDefault() == "--plugin")
                return PluginCommand(args);
            if (args.Contains("--test-updater"))
            {
                Checks.VerifyUpdater().GetAwaiter().GetResult();
                return 0;
            }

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
        Styles.Add(
            new Style(s => s.OfType<FlyoutPresenter>().Class("atlas-menu"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, Theme.Panel),
                    new Setter(TemplatedControl.BorderBrushProperty, Theme.Edge),
                    new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                    new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(10)),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(10)),
                },
            }
        );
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
        var data = Program.Args.Length == 1 ? SmokeEditor.Synthetic(32).ToList() : Osm.Open(Program.Args[^1]);
        Program.Log($"Read {data.Count} objects in {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        doc.Merge(data);
        Program.Log($"Indexed {doc.Index.Shapes.Count} shapes in {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        var meshes = doc
            .Index.Cells.AsParallel()
            .Select(cell =>
                Mesh.Build(cell, doc.Index.CellShapes(cell), s => Cartography.Default(s, default))
            )
            .ToArray();
        Program.Log(
            $"Built {meshes.Length} batches, {meshes.Sum(m => m.Lines.Length)} instances, {meshes.Sum(m => m.Fills.Length) / 3} triangles in {watch.ElapsedMilliseconds} ms"
        );
    }

    static Window ImportedSmoke()
    {
        var scratch = Directory.CreateTempSubdirectory("AtlasForge-imports-");
        Environment.SetEnvironmentVariable("ATLASFORGE_DATA", scratch.FullName);
        var root = PluginHost.DataRoot;
        var installer = new PluginStore(root, includeBundled: false);
        foreach (var name in BundledPlugins.Names)
        {
            var directory = Program.Args.Contains("--sdk-plugins")
                ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "public-plugins"))
                : null;
            using var dll = File.OpenRead(
                directory == null ? BundledPlugins.PathFor(name) : Path.Combine(directory, name + ".dll")
            );
            var entry = installer.Install(dll);
            installer.Entries.Add(entry);
            if (entry.Enabled || installer.Toggle(entry, true) != null)
                throw new Exception("Expected a disabled import and successful approval.");
        }
        var store = new PluginStore(root, includeBundled: false);
        var editor = new SmokeEditor(store);
        void Check()
        {
            if (
                store.Entries.Count != BundledPlugins.Names.Length
                || store.Entries.Any(e =>
                    e.Bundled
                    || e.State != PluginState.Ready
                    || e.Error != null
                    || System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(e.Assembly!)
                        is not PluginContext
                )
            )
                throw new Exception(
                    "Imported plugin failure: "
                        + string.Join(", ", store.Entries.Select(e => e.Id + " " + e.Error))
                );
        }
        Check();
        // Resolve strongly typed diagnostic probes against the imported instances only.
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (_, name) =>
            store.Entries.FirstOrDefault(e => e.AssemblyName == name.Name)?.Assembly;
        editor.Closing += (_, _) => Check();
        editor.Closed += (_, _) =>
        {
            if (store.Entries.Any(e => e.State != PluginState.Stopped || e.Error != null))
                throw new Exception("Imported shutdown failed.");
            scratch.Delete(true);
            Program.Log($"All {store.Entries.Count} plugins ran and stopped as imports.");
        };
        return editor.RunSmoke();
    }

    public static Window Smoke()
    {
#if DEBUG
        if (Program.Args.Contains("--shaders"))
        {
            var store = new PluginStore(Path.GetTempPath(), defaultsOnly: true);
            store.Entries.Add(new("shader-test", "Shader test", () => new ShaderTestPlugin()));
            return new SmokeEditor(store).RunSmoke();
        }
#endif
        if (Program.Args.Contains("--imports"))
            return ImportedSmoke();
        if (Program.Args.Contains("--benchmark") && Program.Args.Contains("--render-stats"))
        {
            var preferences = new PluginPreferences(null);
            preferences.Set("display.renderingStats", true);
            return new SmokeEditor(preferences: preferences).RunSmoke();
        }
        return new SmokeEditor().RunSmoke();
    }
}
