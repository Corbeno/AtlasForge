using System.IO.Compression;
using Avalonia.Interactivity;

namespace AtlasForge.Tests;

public class ExtensionTests : IDisposable
{
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();

    public void Dispose() => temp.Delete(true);

    static PluginEntry Entry(string id, Action<PluginBuilder> configure, params Dependency[] needs) =>
        new(id, id, () => new TestPlugin(configure))
        {
            Manifest = new(id, id, new Version(1, 0, 0), "", "", needs),
        };

    [Fact]
    public void PluginValuesShareUndoAndSurviveFullSaves()
    {
        var doc = new Document();
        var node = doc.Node(new(10, 10));
        var tx = doc.BeginTransaction("example");
        tx.Put(node);
        var input = new[] { 7, 8 };
        tx.SetPluginState("example.list", 2, input);
        input[0] = 0;
        DocumentChange? last = null;
        doc.Changed += change => last = change;
        tx.Commit();
        Assert.Equal("example.list", Assert.Single(last!.PluginKeys));
        Assert.Equal(7, doc.PluginState["example.list"].Read<int[]>()![0]);
        doc.History(false);
        Assert.Empty(doc.Items);
        Assert.Empty(doc.PluginState);
        Assert.False(doc.Dirty);
        doc.History(true);
        Assert.NotNull(doc.Find(node.Key));
        Assert.Equal("example", last.Origin);
        var saved = doc.PluginState;
        var changes = doc.UnsavedChanges.ToArray();
        var path = Path.Combine(temp.FullName, "test.osm");
        Document.SavePluginState(path, saved);
        var remove = doc.BeginTransaction();
        remove.RemovePluginState("example.list");
        remove.Commit();
        doc.MarkSaved(changes, saved);
        Assert.True(doc.Dirty);
        Assert.Empty(doc.PluginState);
        doc.History(false);
        Assert.False(doc.Dirty);
        var loaded = new Document();
        loaded.LoadPluginState(path);
        Assert.Equal(saved["example.list"], loaded.PluginState["example.list"]);
        Assert.False(loaded.Dirty);
        var update = loaded.BeginTransaction();
        update.SetPluginState("other", 1, true);
        update.Commit();
        Assert.True(loaded.Dirty);
        Assert.Empty(loaded.UnsavedChanges);
        loaded.History(false);
        Assert.False(loaded.Dirty);
        loaded.History(true);
        Assert.True(loaded.PluginState["other"].Read<bool>());
    }

    [Fact]
    public void CompanionWriteFailureRestoresMap()
    {
        var path = Path.Combine(temp.FullName, "map.osm");
        File.WriteAllText(path, "previous");
        var doc = new Document();
        var batch = doc.BeginTransaction();
        batch.SetPluginState("example", 1, true);
        batch.Commit();
        var blocked = Directory.CreateDirectory(path + ".atlasforge.json");
        var error = Record.Exception(() => FilesPlugin.SaveMap(path, [], doc.PluginState));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Equal("previous", File.ReadAllText(path));
        blocked.Delete();
        FilesPlugin.SaveMap(path, [], doc.PluginState);
        Assert.Empty(Osm.Open(path));
        var loaded = new Document();
        loaded.LoadPluginState(path);
        Assert.True(loaded.PluginState["example"].Read<bool>());
    }

    [Fact]
    public void InvalidMapEditCannotPublishPluginData()
    {
        var doc = new Document();
        var batch = doc.BeginTransaction();
        batch.Put(doc.Way([1, 2], false));
        batch.SetPluginState("test", 1, "hello");
        Assert.Throws<InvalidOperationException>(batch.Commit);
        Assert.Empty(doc.PluginState);
        Assert.Equal(0, doc.UndoCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => batch.SetPluginState("bad", 0, true));
        var path = Path.Combine(temp.FullName, "bad.osm");
        File.WriteAllText(path + ".atlasforge.json", "null");
        Assert.Throws<InvalidDataException>(() => doc.LoadPluginState(path));
    }

    [Fact]
    public async Task OnlyFailingContributionIsSuspended()
    {
        var calls = 0;
        var ok = 0;
        var entry = Entry("faulty", p =>
        {
            p.Command("fail", _ =>
            {
                calls++;
                throw new InvalidOperationException("broken");
            });
            p.Command("ok", _ => ok++);
            p.ContextMenu("test", "ok", "Okay");
        });
        var registry = new PluginRegistry();
        registry.Start([entry], temp.FullName);
        for (int i = 0; i < 5; i++)
            Assert.False(await registry.RunAsync("fail", null!, default));
        Assert.True(Assert.Single(entry.Faults).Suspended);
        Assert.Equal(3, calls);
        Assert.True(await registry.RunAsync("ok", null!, default));
        Assert.Equal(1, ok);
        Assert.Empty(registry.FeatureMenu(null!));
        Assert.Equal("ok", Assert.Single(registry.FeatureMenu(null!, "test")).Id);
        entry.Retry();
        Assert.False(await registry.RunAsync("fail", null!, default));
        Assert.Equal(4, calls);
    }

    [Fact]
    public void FeatureRulesCanBeReplacedAndRemovedOnLoadedData()
    {
        var doc = new Document();
        var a = doc.Node(new(10, 10));
        var b = doc.Node(new(90, 10));
        var c = doc.Node(new(50, 90));
        Feature Ring(string tag, string value) =>
            doc.Way([a.Key.Id, b.Key.Id, c.Key.Id, a.Key.Id], false) with
            {
                Tags = new Dictionary<string, string> { [tag] = value },
            };
        var park = Ring("leisure", "dog_park");
        var wall = Ring("building:part", "yes");
        var road = Ring("highway", "path");
        doc.Merge([a, b, c, park, wall, road]);
        var registry = new PluginRegistry();
        var plugins = BundledPlugins.Create();
        Assert.Equal("Dog Park", Osm.Describe(park));
        Assert.True(Osm.IsBuilding(wall));
        Assert.False(Osm.IsBuilding(Ring("building", "no")));
        Assert.True(Osm.IsArea(park));
        Assert.False(Osm.IsArea(road));
        Assert.False(Osm.IsArea(Ring("area", "yes") with { Nodes = [a.Key.Id, b.Key.Id] }));
        Assert.Equal("Dog Park", doc.Title(park));
        Assert.False(doc.IsArea(road));
        Assert.True(doc.IsArea(wall));
        Assert.Equal(0, doc.Index.Shapes[wall.Key].AreaPriority);

        registry.Activate(plugins.Single(p => p.Id == "vector-map"), temp.FullName);
        registry.Activate(Entry("custom", p =>
            {
                p.GeometryRule("custom.path", 10, f => f.Key == road.Key ? true : null);
                p.FeatureTitle("custom.name", 10, f => f.Key == park.Key ? "Park" : null);
                p.AreaPriority("custom.order", 10, f =>
                    f.Key == road.Key ? -10
                    : f.Key == park.Key ? 200
                    : null
                );
            }), temp.FullName);
        registry.BindRules(doc);
        Assert.Equal("Park", doc.Title(park));
        Assert.Equal("Dog Park", Osm.Describe(park));
        Assert.True(doc.IsArea(road));
        Assert.False(Osm.IsArea(road));
        var shapes = new[] { park, wall, road }.Select(f => doc.Index.Shapes[f.Key]).ToArray();
        var mesh = Mesh.Build(default, shapes, s => Cartography.Default(s, default));
        Assert.Equal([-10, 100, 200], mesh.AreaLayers.Select(l => l.Priority));
        Assert.Equal([road.Key, wall.Key, park.Key], mesh.FillRings.Select(r => r.Area.Data.Key));
        Assert.Equal(park.Key, doc.Index.Pick(new(50, 10), 2, areaInset: 16)?.Data.Key);
        Assert.Equal(park.Key, doc.Index.Pick(new(50, 20), 2, areaInset: 16)?.Data.Key);
        new PluginRegistry().BindRules(doc);
        Assert.Equal("Dog Park", doc.Title(park));
        Assert.True(doc.Index.Shapes[park.Key].IsArea);
        Assert.False(doc.Index.Shapes[road.Key].IsArea);
        Assert.Equal(0, doc.Index.Shapes[park.Key].AreaPriority);
    }

    [Fact]
    public void GeometryRulesRebuildExistingShapesAndMeshExtensionsKeepStandardOffsets()
    {
        var doc = new Document();
        var nodes = new[] { doc.Node(new(1, 1)), doc.Node(new(4, 1)), doc.Node(new(4, 4)) };
        var way = doc.Way([nodes[0].Key.Id, nodes[1].Key.Id, nodes[2].Key.Id, nodes[0].Key.Id], false) with
        {
            Tags = new Dictionary<string, string> { { "highway", "path" } },
        };
        doc.Merge(nodes.Append(way));
        Assert.False(doc.Index.Shapes[way.Key].IsArea);
        doc.SetFeatureRules(_ => true, _ => "Custom");
        var shape = doc.Index.Shapes[way.Key];
        Assert.True(shape.IsArea);
        Assert.Equal("area", doc.Geometry(way));
        Assert.Equal("Custom", doc.Title(way));
        var mesh = Mesh.Build(
            shape.Bucket,
            [shape],
            s => Cartography.Default(s, default),
            [new(250, (_, _) => [new(new(1, 1), new(12000, 13000), 4, 0xff00ff)])]
        );
        Assert.NotEmpty(mesh.Fills);
        Assert.Equal(1, mesh.Starts[^1] - mesh.Starts[^2]);
        Assert.True(mesh.Bounds.Contains(new Point(12000, 13000)));
        doc.SetFeatureRules(null, null);
        Assert.False(doc.Index.Shapes[way.Key].IsArea);
    }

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
            Manifest = new("old", "old", new Version(1, 0, 0), "", "", []) { Api = ">=3.0.0" },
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
        var vetoed = false;
        var guard = Entry("guard", b =>
            b.WrapCommand("go", (_, _, _) =>
            {
                vetoed = true;
                return Task.CompletedTask;
            })
        );
        var registry = new PluginRegistry();
        registry.Start([guard, command], temp.FullName);
        Assert.True(await registry.RunAsync("go", null!, default));
        Assert.True(vetoed);
        Assert.Equal(0, runs);
        var broken = Entry("broken", b => b.WrapCommand("go", (_, _, _) => throw new Exception("blocked")));
        registry = new PluginRegistry();
        registry.Start([broken, command], temp.FullName);
        for (int attempt = 0; attempt < 5; attempt++)
            Assert.False(await registry.RunAsync("go", null!, default));
        Assert.Equal(0, runs);
        Assert.Equal("blocked", broken.Error);
        Assert.Null(command.Error);
    }

    [Fact]
    public void SuspendedSourceCallbackDoesNotBlockOtherOperations()
    {
        var registry = new PluginRegistry();
        var entry = Entry("provider", b => b.Service<string>("active"));
        registry.Start([entry], temp.FullName);
        int attempts = 0;
        for (int i = 0; i < 4; i++)
            registry.WithSource<string>("draw", _ =>
            {
                attempts++;
                throw new InvalidOperationException("broken");
            });
        Assert.Equal(3, attempts);
        string? stopped = null;
        registry.WithSource<string>("deactivate", source => stopped = source);
        Assert.Equal("active", stopped);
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
        Assert.Equal(">=2.0.0 <3.0.0", entry.Manifest.Api);
        Assert.Contains("fixture.service", entry.Manifest.Capabilities.Keys);
        Assert.Contains("editing", entry.Manifest.After);
        Assert.Contains("fixture.optional", entry.Manifest.Before);
        Assert.Null(store.Toggle(entry, true));
        var installed = new PluginStore(temp.FullName);
        var registry = new PluginRegistry();
        registry.Start(installed.Entries, temp.FullName, target: entry.Id);
        Assert.Equal(42, await registry.RunCli(entry.Id, "asset", [], default));
        Assert.Equal(
            ["editing", "fixture", "live"],
            installed.Entries.Where(e => e.Active).Select(e => e.Id).Order()
        );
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
