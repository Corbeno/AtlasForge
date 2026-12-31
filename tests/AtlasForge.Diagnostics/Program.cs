using System.Diagnostics;
using Avalonia.Controls;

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

    [STAThread]
    public static int Main(string[] args)
    {
        Started = Stopwatch.GetTimestamp();
        Args = args;
        var profile = Directory.CreateTempSubdirectory("AtlasForge-checks-");
        Environment.SetEnvironmentVariable("ATLASFORGE_DATA", profile.FullName);
        PluginHost.Initialize(args, Log);
        if (!args.Contains("--imports") && !args.Contains("--examples"))
            System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += BundledPlugins.ResolveDiagnostic;
        try
        {
            if (args.Contains("--test-updater"))
            {
                Checks.VerifyUpdater().GetAwaiter().GetResult();
                return 0;
            }

            if (args.Contains("--test"))
            {
                if (args.Contains("--scale"))
                    Checks.Scale();
                else
                    Checks.Run();
                return 0;
            }
            var result = App.Run(args, Checks.Smoke);
            if (args.Contains("--workflow"))
                Log($"Managed heap after shutdown {GC.GetTotalMemory(true):N0} bytes");
            return result;
        }
        catch (Exception e)
        {
            Log(e.ToString());
            Console.Error.WriteLine(e);
            return 1;
        }
        finally
        {
            profile.Delete(true);
        }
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
        var examples = Program.Args.Contains("--examples");
        var directory = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "public-plugins")
        );
        var names = examples ? new[] { "NodeHalo", "CenterNode", "PixelGrid" } : BundledPlugins.Names;
        if (examples)
            directory = Path.Combine(directory, "Examples");
        foreach (var name in names)
        {
            using var dll = File.OpenRead(
                examples || Program.Args.Contains("--sdk-plugins")
                    ? Path.Combine(directory, name + ".dll")
                    : BundledPlugins.PathFor(name)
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
                store.Entries.Count != names.Length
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
        if (Program.Args.Contains("--imports") || Program.Args.Contains("--examples"))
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
