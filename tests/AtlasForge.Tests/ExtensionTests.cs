using System.IO.Compression;
using Avalonia.Interactivity;

namespace AtlasForge.Tests;

public class ExtensionTests : IDisposable
{
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();

    public void Dispose() => temp.Delete(true);

    sealed class Sample(Action<PluginBuilder> configure) : IAtlasPlugin
    {
        public void Configure(PluginBuilder p) => configure(p);
    }

    static PluginEntry Entry(string id, Action<PluginBuilder> configure, params Dependency[] needs) =>
        new(id, id, () => new Sample(configure))
        {
            Manifest = new(id, id, new Version(1, 0, 0), "", "", needs),
        };

    [Fact]
    public void ProvidersRemainDistinctAndSelectionIsPersisted()
    {
        var store = new PluginStore(temp.FullName);
        var replacement = Entry("other", b => b.Service<string>("replacement"));
        replacement.Manifest.Capabilities.Add("atlas.snapping", new Version(1, 0, 0));
        var consumer = Entry(
            "consumer",
            b => b.Service<string>("consumer"),
            new Dependency("atlas.snapping", ">=1.0.0", false, true)
        );
        store.Entries.AddRange([consumer, replacement]);
        Assert.Null(store.SelectProvider("atlas.snapping", replacement));
        var registry = new PluginRegistry();
        registry.Start(store.Entries, temp.FullName);
        Assert.Same(replacement, consumer.Capabilities["atlas.snapping"]);
        Assert.Equal("replacement", registry.GetService<string>("other"));
        Assert.Equal("consumer", registry.GetService<string>());
        Assert.Equal(2, registry.GetServices<string>().Count);
        Assert.Contains(consumer, store.ChangesFor(replacement, false));
        Assert.Null(store.SelectProvider("atlas.snapping", store.Entries.Single(e => e.Id == "editing")));
        Assert.Contains(
            "atlas.snapping",
            new PluginStore(temp.FullName).Entries.Single(e => e.Id == "editing").Preferred
        );
    }

    [Fact]
    public void CapabilityWorksWithOriginalDisabledAndRejectsIncompatibleVersions()
    {
        var dep = new Dependency("atlas.snapping", ">=1.0.0", false, true);
        var store = new PluginStore(temp.FullName);
        store.Entries.Single(e => e.Id == "editing").Enabled = false;
        var other = Entry("other", _ => { });
        other.Manifest.Capabilities[dep.Id] = new Version(1, 1, 0);
        var client = Entry("client", _ => { }, dep);
        var future = Entry("future", _ => { }, dep with { Range = ">=2.0.0" });
        var incompatible = new PluginEntry("old", "old", () => throw new Exception("must not run"))
        {
            Manifest = new("old", "old", new Version(1, 0, 0), "", "", []) { Api = ">=2.0.0" },
        };

        store.Entries.AddRange([client, future, other, incompatible]);
        var plan = new PluginPlan(store.Entries);
        Assert.Same(other, plan.Provider(dep));
        Assert.Contains(client, plan.Order);
        Assert.Contains("compatible", plan.Errors[future]);
        Assert.Contains("SDK", plan.Errors[incompatible]);
    }

    [Fact]
    public async Task OrderPriorityAndMiddlewareCompose()
    {
        var log = new List<string>();
        var command = Entry("base", b =>
        {
            b.Command("go", _ => log.Add("go"));
            b.Input((_, _) => log.Add("base"), 100);
        });
        var a = Entry("a", b =>
        {
            b.WrapCommand("go", async (_, next, _) =>
            {
                log.Add("a");
                await next();
                log.Add("end");
            });
            b.Input((_, _) => log.Add("a"));
        });
        var b = Entry("b", p =>
        {
            p.WrapCommand("go", async (_, next, _) =>
            {
                log.Add("b");
                await next();
            });
            p.Input((_, _) => log.Add("b"));
        });
        a.Manifest.Before.Add("b");
        a.Manifest.After.Add("base");
        var registry = new PluginRegistry();
        registry.Start([b, a, command], temp.FullName);
        Assert.True(await registry.RunAsync("go", null!, default));
        registry.Input(null!, new RoutedEventArgs());
        Assert.Equal(["a", "b", "go", "end", "base", "b", "a"], log);
        command.Manifest.After.Add("b");
        Assert.Equal(3, new PluginPlan([command, a, b]).Errors.Count);
    }

    [Fact]
    public async Task WrapperCanVetoAndOwnsItsExceptions()
    {
        var runs = 0;
        var command = Entry("base", b => b.Command("go", _ => runs++));
        var guard = Entry("guard", b => b.WrapCommand("go", (_, _, _) => Task.CompletedTask));
        var registry = new PluginRegistry();
        registry.Start([guard, command], temp.FullName);
        await registry.RunAsync("go", null!, default);
        Assert.Equal(0, runs);
        var broken = Entry("broken", b => b.WrapCommand("go", (_, _, _) => throw new Exception("blocked")));
        registry = new PluginRegistry();
        registry.Start([broken, command], temp.FullName);
        Assert.False(await registry.RunAsync("go", null!, default));
        Assert.Equal("blocked", broken.Error);
        Assert.Null(command.Error);
    }

    sealed class Life(string id, List<string> log, bool fail = false) : IAtlasPlugin, IPluginLifecycle
    {
        public void Configure(PluginBuilder p)
        {
            p.Command(id, _ => { });
            p.Service<string>(id);
        }

        public async Task InitializeAsync(Editor editor, CancellationToken token)
        {
            await Task.Yield();
            log.Add("start " + id);
            if (fail)
                throw new Exception("failed");
        }

        public async Task ShutdownAsync(CancellationToken token)
        {
            await Task.Yield();
            log.Add("stop " + id);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupFailureRollsBackAndShutdownReverses(bool fail)
    {
        var log = new List<string>();
        var provider = new PluginEntry("p", "p", () => new Life("p", log, fail));
        var consumer = new PluginEntry("c", "c", () => new Life("c", log))
        {
            Manifest = new("c", "c", new Version(1, 0, 0), "", "", [new Dependency("p", "*", false)]),
        };
        var registry = new PluginRegistry();
        registry.Start([consumer, provider], temp.FullName);
        await registry.InitializeAsync(null!);
        Assert.Equal(!fail, consumer.Active);
        Assert.Equal(!fail, registry.HasCommand("c"));
        Assert.Equal(!fail, registry.HasCommand("p"));
        Assert.Equal(fail, registry.GetService<string>("p") == null);
        await registry.ShutdownAsync(null!);
        if (fail)
            Assert.Equal(["start p", "stop p"], log);
        else
            Assert.Equal(["start p", "start c", "stop c", "stop p"], log);
    }

    static MemoryStream Archive(string asset)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            zip.CreateEntryFromFile(typeof(FixturePlugin).Assembly.Location, "Fixture.dll");
            using var writer = new StreamWriter(zip.CreateEntry(asset).Open());
            writer.Write("42");
        }
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task ApprovedPackageLoadsAssetsAndCliOnlyForChosenGraph()
    {
        var store = new PluginStore(temp.FullName);
        using var archive = Archive("assets/value.txt");
        var entry = store.Install(archive);
        Assert.False(entry.Enabled);
        Assert.Null(entry.Package);
        Assert.Equal(">=1.0.0 <2.0.0", entry.Manifest.Api);
        Assert.Contains("fixture.service", entry.Manifest.Capabilities.Keys);
        Assert.Contains("editing", entry.Manifest.After);
        Assert.Contains("fixture.optional", entry.Manifest.Before);
        Assert.Null(store.Toggle(entry, true));
        var installed = new PluginStore(temp.FullName);
        var registry = new PluginRegistry();
        registry.Start(installed.Entries, temp.FullName, target: entry.Id);
        Assert.Equal(42, await registry.RunCli(entry.Id, "asset", [], default));
        Assert.Equal(2, installed.Entries.Count(e => e.Active));
        File.AppendAllText(entry.InstalledPath!, "changed");
        Assert.False(new PluginStore(temp.FullName).Entries.Single(e => e.Id == entry.Id).Enabled);
    }

    [Theory]
    [InlineData("assets/../outside")]
    [InlineData("second.dll")]
    [InlineData("lib/subfolder/file.dll")]
    public void RejectsInvalidPackageLayouts(string path)
    {
        using var archive = Archive(path);
        Assert.Throws<InvalidDataException>(() => new PluginStore(temp.FullName).Install(archive));
    }
}
