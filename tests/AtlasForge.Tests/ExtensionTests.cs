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
    public void CustomRelationGeometrySharesCellInvalidationAndAreaPriority()
    {
        var doc = new Document();
        var a = doc.Node(new(10, 10));
        var b = doc.Node(new(110, 10));
        var c = doc.Node(new(10, 110));
        var way = doc.Way([a.Key.Id, b.Key.Id, c.Key.Id, a.Key.Id], true);
        var group = new Feature(
            new(Kind.Relation, 21),
            1,
            default,
            [],
            new() { ["type"] = "site" },
            [new(way.Key, "outline")]
        );
        doc.Merge([a, b, c, way, group]);
        var registry = new PluginRegistry();
        registry.Activate(Entry("sites", p =>
            {
                p.RelationGeometry("sites.footprints", 10, (d, feature) =>
                    d.Index.Shapes.TryGetValue(feature.Members[0].Ref, out var member)
                        ? new Shape(feature, member.Points, member.Box) { IsArea = true }
                        : null
                );
                p.AreaPriority("sites.first", 10, f => f.Key == group.Key ? 250 : null);
            }), temp.FullName);
        registry.BindRules(doc);
        var old = doc.Index.RelationShapes[group.Key];
        Assert.Equal(250, old.AreaPriority);
        Assert.Equal(group.Key, doc.Index.Pick(new(45, 20), 2, areaInset: 15)?.Data.Key);
        Assert.Equal(way.Key, doc.Index.Pick(new(45, 20), 2, waysOnly: true, areaInset: 15)?.Data.Key);
        Assert.Equal(a.Key, doc.Index.Pick(a.Position, 2, areaInset: 15)?.Data.Key);
        Assert.DoesNotContain(doc.Index.Enclosed(old.Box), f => f.Key == group.Key);
        using (doc.Index.HideShapes([group.Key]))
        {
            using (doc.Index.HideShapes([group.Key, way.Key]))
                Assert.DoesNotContain(old, doc.Index.CellShapes(old.Bucket));
            Assert.True(doc.Index.IsHidden(group.Key));
            Assert.False(doc.Index.IsHidden(way.Key));
            Assert.Equal(group.Key, doc.Index.Pick(new(45, 20), 2, areaInset: 15)?.Data.Key);
        }
        var snapshot = doc.Index.CellShapes(old.Bucket);
        doc.Index.TakeDirty();
        doc.Commit([b with { Position = new(610, 10) }]);
        var moved = doc.Index.RelationShapes[group.Key];
        Assert.NotEqual(old.Bucket, moved.Bucket);
        Assert.Contains(old.Bucket, doc.Index.Dirty);
        Assert.Contains(moved.Bucket, doc.Index.Dirty);
        Assert.Contains(old, snapshot);
        Assert.DoesNotContain(old, doc.Index.CellShapes(old.Bucket));
        Assert.Contains(moved, doc.Index.CellShapes(moved.Bucket));
        new PluginRegistry().BindRules(doc);
        Assert.Empty(doc.Index.RelationShapes);
        Assert.Equal(way.Key, doc.Index.Pick(new(45, 20), 2, areaInset: 15)?.Data.Key);
    }

    [Fact]
    public void FailingFeatureRuleDefersWithoutSuspendingOtherRules()
    {
        int calls = 0;
        var entry = Entry("titles", p =>
        {
            p.FeatureTitle("fallback", 0, _ => "Fallback");
            p.FeatureTitle("broken", 5, _ =>
            {
                calls++;
                throw new InvalidOperationException("Bad title");
            });
            p.FeatureTitle("preferred", 10, f => f.Key.Id == 1 ? "Preferred" : null);
        });
        var registry = new PluginRegistry();
        registry.Activate(entry, temp.FullName);
        var doc = new Document();
        registry.BindRules(doc);
        var node = new Feature(Key.N(1), 1, default, []);
        Assert.Equal("Preferred", doc.Title(node));
        Assert.Equal(0, calls);
        for (int i = 0; i < 5; i++)
            Assert.Equal("Fallback", doc.Title(node with { Key = Key.N(2) }));
        Assert.Equal(3, calls);
        Assert.True(Assert.Single(entry.Faults).Suspended);
        Assert.Equal("Preferred", doc.Title(node));
    }

    [Fact]
    public void ContextMenuPromotesAnActionOnlyForMatchingTargets()
    {
        var matching = false;
        var entry = Entry("review", p =>
        {
            p.Command("inspect", _ => { });
            p.ContextMenu(
                "test",
                "inspect",
                "Inspect",
                group: "Tools/Review",
                section: "checks",
                groupIcon: "check",
                promote: _ => matching ? 7 : null
            );
        });
        var registry = new PluginRegistry();
        registry.Start([entry], temp.FullName);
        matching = true;
        var promoted = Assert.Single(registry.FeatureMenu(null!, "test")).Item;
        Assert.Equal(7, promoted.Order);
        Assert.Empty(promoted.Group);
        Assert.Empty(promoted.Section);
        matching = false;
        var normal = Assert.Single(registry.FeatureMenu(null!, "test")).Item;
        Assert.Equal("Tools/Review", normal.Group);
        Assert.Equal("checks", normal.Section);
        Assert.Equal("check", normal.GroupIcon?.Id);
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
            p.ContextMenu("test", "ok", "Okay", icon: "check");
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
        var entryInMenu = Assert.Single(registry.FeatureMenu(null!, "test"));
        Assert.Equal("ok", entryInMenu.Id);
        Assert.Equal("check", entryInMenu.Item.Icon?.Id);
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
        var original = doc.Index.Shapes[way.Key];
        doc.SetFeatureRules(_ => true, _ => "Custom");
        var shape = doc.Index.Shapes[way.Key];
        Assert.False(original.IsArea);
        Assert.True(original.Points.Equals(shape.Points));
        Assert.Same(shape, Assert.Single(doc.Index.CellShapes(shape.Bucket), s => s.Data.Key == way.Key));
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

    sealed class NoSnap : ISnappingService
    {
        public SnapHit? Find(Document document, SnapQuery query) => null;
    }

    [Fact]
    public void ProvidersRemainDistinctAndSelectionIsPersisted()
    {
        var store = new PluginStore(temp.FullName);
        var alternative = new NoSnap();
        var replacement = Entry("other", b =>
        {
            b.Service<string>("replacement");
            b.Service<ISnappingService>(alternative);
        });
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
        var provider = store.Entries.Single(e => e.Id == "editing").Capabilities["atlas.snapping"];
        Assert.Same(replacement, provider);
        Assert.Same(alternative, registry.GetService<ISnappingService>(provider.Id));
        Assert.Equal("replacement", registry.GetService<string>("other"));
        Assert.Equal("consumer", registry.GetService<string>());
        Assert.Equal(2, registry.GetServices<string>().Count);
        Assert.Equal([replacement], store.ChangesFor(replacement, false).ToArray());
        Assert.Null(store.Toggle(replacement, false));
        Assert.Equal(
            "snapping",
            new PluginPlan(store.Entries).Provider(consumer.Manifest.Dependencies[0])?.Id
        );
        Assert.Same(replacement, consumer.Capabilities["atlas.snapping"]);
        Assert.Null(store.Toggle(replacement, true));
        Assert.Same(replacement, new PluginPlan(store.Entries).Provider(consumer.Manifest.Dependencies[0]));
        Assert.Null(store.SelectProvider("atlas.snapping", store.Entries.Single(e => e.Id == "snapping")));
        Assert.Contains(
            "atlas.snapping",
            new PluginStore(temp.FullName).Entries.Single(e => e.Id == "snapping").Preferred
        );
    }

    [Fact]
    public void DependentAlternativeCannotKeepARequiredConsumerEnabled()
    {
        var store = new PluginStore(temp.FullName, includeBundled: false);
        var primary = Entry("primary", _ => { });
        var secondary = Entry("secondary", _ => { }, new Dependency("primary", "*", false));
        var need = new Dependency("example.format", "*", false, true);
        var consumer = Entry("consumer", _ => { }, need);
        foreach (var item in new[] { primary, secondary })
            item.Manifest.Capabilities[need.Id] = new Version(1, 0, 0);
        primary.Preferred.Add(need.Id);
        store.Entries.AddRange([consumer, primary, secondary]);
        var changes = store.ChangesFor(primary, false);
        Assert.Equal(3, changes.Count);
        Assert.Contains(consumer, changes);
        Assert.Contains(secondary, changes);
        Assert.Same(primary, changes.Last());
    }

    [Fact]
    public void ProviderSelectionCannotCreateADependencyCycle()
    {
        var store = new PluginStore(temp.FullName, includeBundled: false);
        var need = new Dependency("example.format", "*", false, true);
        var consumer = Entry("consumer", _ => { }, need);
        var primary = Entry("primary", _ => { });
        var alternate = Entry("alternate", _ => { }, new Dependency("consumer", "*", false));
        foreach (var provider in new[] { primary, alternate })
            provider.Manifest.Capabilities[need.Id] = new Version(1, 0, 0);
        store.Entries.AddRange([primary, consumer, alternate]);
        Assert.NotNull(store.SelectProvider(need.Id, alternate));
        Assert.Empty(store.ProviderSelection);
        Assert.Same(primary, new PluginPlan(store.Entries).Provider(need));
    }

    [Fact]
    public void ProviderSelectorRejectsDisabledIncompatibleAndBlockedProviders()
    {
        var store = new PluginStore(temp.FullName, includeBundled: false);
        var needs = new Dependency("example.format", ">=1.0.0 <2.0.0", true, true);
        var consumer = Entry("consumer", _ => { }, needs);
        var available = Entry("default", _ => { });
        var blocked = Entry("blocked", _ => { }, new Dependency("missing", "*", false));
        var disabled = new PluginEntry(
            "import",
            "Import",
            () => throw new Exception("must not run"),
            "digest"
        );
        var future = Entry("future", _ => { });
        foreach (var item in new[] { available, blocked, disabled })
            item.Manifest.Capabilities[needs.Id] = new Version(1, 0, 0);
        future.Manifest.Capabilities[needs.Id] = new Version(2, 0, 0);
        store.Entries.AddRange([consumer, blocked, available, disabled, future]);
        Assert.Same(available, new PluginPlan(store.Entries).Provider(needs));
        Assert.Same(available, Assert.Single(new PluginPlan(store.Entries).Choices(needs.Id)));
        foreach (var item in new[] { blocked, disabled, future })
            Assert.NotNull(store.SelectProvider(needs.Id, item));
        Assert.False(disabled.Enabled);
        Assert.Empty(store.ProviderSelection);
        Assert.Null(store.SelectProvider(needs.Id, available));
        var withoutProvider = new PluginStore(temp.FullName, includeBundled: false);
        Assert.Equal((needs.Id, available.Id), Assert.Single(withoutProvider.Preferences));
        Assert.Null(withoutProvider.SelectProvider(needs.Id, null));
        Assert.Empty(new PluginStore(temp.FullName, includeBundled: false).ProviderSelection);
    }

    [Fact]
    public void BoundOperationsAttributeFaultsToTheProviderAndRecoverOnRetry()
    {
        var registry = new PluginRegistry();
        var needs = new Dependency("example.format", "*", true, true);
        var consumer = Entry("consumer", _ => { }, needs);
        var provider = Entry("provider", builder => builder.Service<string>("format"));
        provider.Manifest.Capabilities[needs.Id] = new Version(1, 0, 0);
        registry.Start([consumer, provider], temp.FullName);
        var calls = 0;
        var format = registry.BindCapability<string, int, string>(
            consumer.Id,
            needs.Id,
            "print",
            (value, count) => ++calls <= 3 ? throw new InvalidOperationException("broken") : value + count,
            "fallback"
        );
        var length = registry.BindCapability<string, int, int>(
            consumer.Id,
            needs.Id,
            "length",
            (s, n) => s.Length + n,
            -1
        );
        for (int i = 0; i < 5; i++)
            Assert.Equal("fallback", format(i));
        Assert.Equal(3, calls);
        Assert.True(Assert.Single(provider.Faults).Suspended);
        Assert.Empty(consumer.Faults);
        Assert.Equal(7, length(1));
        provider.Retry();
        Assert.Equal("format5", format(5));
        provider.Active = false;
        Assert.Equal("fallback", format(6));
        Assert.Equal(4, calls);
    }

    [Fact]
    public void CapabilityWorksWithOriginalDisabledAndRejectsIncompatibleVersions()
    {
        var dep = new Dependency("atlas.snapping", ">=1.0.0", false, true);
        var store = new PluginStore(temp.FullName);
        store.Entries.Single(e => e.Id == "snapping").Enabled = false;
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
            ["editing", "fixture", "snapping", "vector-map"],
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
