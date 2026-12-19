namespace AtlasForge.Tests;

public sealed class DependencyTests : IDisposable
{
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();

    public void Dispose() => temp.Delete(true);

    sealed class Probe : IAtlasPlugin
    {
        public void Configure(PluginBuilder p) => p.Command(p.Id, _ => { });
    }

    static PluginEntry Entry(string id, params Dependency[] dependencies) =>
        new(id, id, () => new Probe()) { Manifest = new(id, id, new Version(1, 2, 0), "", "", dependencies) };

    [Fact]
    public void PlansOrderByRequirementsAndExplainBlockedChains()
    {
        var consumer = Entry("consumer", new Dependency("provider", ">=1.0.0 <2.0.0", false));
        var provider = Entry("provider", new Dependency("missing", "*", false));
        var first = Entry("first", new Dependency("second", "*", false));
        var second = Entry("second", new Dependency("first", "*", false));
        var optional = Entry("optional", new Dependency("provider", "*", true));
        var incompatible = Entry("incompatible", new Dependency("optional", ">=2.0.0", false));
        var plan = new PluginPlan([consumer, provider, first, second, optional, incompatible]);
        Assert.Same(optional, Assert.Single(plan.Order));
        Assert.Contains("missing", plan.Errors[consumer]);
        Assert.Contains("cycle", plan.Errors[first]);
        Assert.Contains("cycle", plan.Errors[second]);
        Assert.Contains("installed 1.2.0", plan.Errors[incompatible]);
    }

    [Fact]
    public void FailedConfigurationBlocksRequiredDependentsOnly()
    {
        var registry = new PluginRegistry();
        var broken = new PluginEntry("broken", "Broken", () =>
            throw new InvalidOperationException("startup failure")
        );
        var optional = Entry("optional", new Dependency("broken", "*", true));
        var consumer = Entry("consumer", new Dependency("broken", "*", false));
        var child = Entry("child", new Dependency("consumer", "*", false));
        registry.Start([optional, child, consumer, broken], temp.FullName);
        Assert.Equal("startup failure", broken.Error);
        Assert.Contains("startup failure", child.Error);
        Assert.False(consumer.Active);
        Assert.True(optional.Active);
        Assert.Empty(optional.Providers);
    }

    [Fact]
    public void OptionalCyclesWireBeforeStartingWithoutForcingActivation()
    {
        var a = Entry("a", new Dependency("b", "*", true));
        var b = Entry("b", new Dependency("a", "*", true));
        var registry = new PluginRegistry();
        registry.Start([a, b], temp.FullName);
        Assert.Same(b, a.Providers["b"]);
        Assert.Same(a, b.Providers["a"]);
    }

    [Fact]
    public void DependentDllUsesTheApprovedProvidersActualContract()
    {
        var store = new PluginStore(temp.FullName, includeBundled: false);
        PluginEntry Install(Type type)
        {
            using var stream = File.OpenRead(type.Assembly.Location);
            var entry = store.Install(stream);
            store.Entries.Add(entry);
            return entry;
        }
        var consumer = Install(typeof(FixturePlugin));
        Assert.Equal("Tests", consumer.Manifest.Author);
        Assert.Equal("Import fixture", consumer.Manifest.Description);
        Assert.Equal(new Version(1, 2, 0), consumer.Manifest.Version);
        Assert.Throws<InvalidOperationException>(() => store.ChangesFor(consumer, true));
        var provider = Install(typeof(EditingPlugin));
        var changes = store.ChangesFor(consumer, true);
        Assert.Equal([provider, consumer], changes.ToArray());
        Assert.All(changes, e =>
        {
            Assert.False(e.Enabled);
            Assert.Null(e.Assembly);
        });
        Assert.Null(store.SetEnabled(changes, true));
        var registry = new PluginRegistry();
        registry.Start(store.Entries, temp.FullName, true);
        Assert.All(changes, e => Assert.Null(e.Assembly));
        registry.Start(store.Entries, temp.FullName);
        Assert.True(consumer.Active, consumer.Error);
        Assert.Same(provider.Assembly, registry.GetService<Type>()!.Assembly);
        Assert.NotSame(typeof(EditingPlugin).Assembly, provider.Assembly);
        Assert.Equal([consumer, provider], store.ChangesFor(provider, false).ToArray());
        Assert.Null(store.SetEnabled(store.ChangesFor(provider, false), false));
        Assert.All(new PluginStore(temp.FullName, includeBundled: false).Entries, e =>
            Assert.False(e.Enabled)
        );
    }

    [Fact]
    public void ChangedProviderCannotUsePreviousApproval()
    {
        var store = new PluginStore(temp.FullName);
        using var stream = File.OpenRead(typeof(FixturePlugin).Assembly.Location);
        var entry = store.Install(stream);
        Assert.Null(store.Toggle(entry, true));
        var approved = new PluginStore(temp.FullName);
        var path = Directory.GetFiles(Path.Combine(temp.FullName, "plugins")).Single();
        File.AppendAllText(path, "changed");
        new PluginRegistry().Start(approved.Entries, temp.FullName);
        Assert.Contains("changed", approved.Entries.Single(e => !e.Bundled).Error);
        Assert.False(new PluginStore(temp.FullName).Entries.Single(e => !e.Bundled).Enabled);
    }
}
