using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge.Tests;

public class KeybindTests
{
    readonly Dictionary<string, Shortcut> keys;
    readonly KeybindStore store;

    public KeybindTests()
    {
        var registry = new PluginRegistry();
        registry.Start(BundledPlugins.Create(), Path.GetTempPath());
        keys = registry.Shortcuts.ToDictionary(s => s.Id);
        store = new(keys.Values);
    }

    sealed class LocalPlugin : IAtlasPlugin
    {
        public void Configure(PluginBuilder p)
        {
            p.Command(p.Id + ".action", _ => { });
            p.RegisterShortcut(
                new Shortcut(
                    "test.local",
                    "Test",
                    "Find",
                    ShortcutScope.Named("test.local", true),
                    [new(K.F7)]
                )
            );
        }
    }

    [Fact]
    public void LocalBindingsAreEditableAndDuplicateIdsFailBeforePublication()
    {
        var registry = new PluginRegistry();
        registry.Activate(new PluginEntry("one", "One", () => new LocalPlugin()), Path.GetTempPath());
        var local = Assert.Single(registry.Shortcuts);
        var store = new KeybindStore(registry.Shortcuts);
        var key = new KeyEventArgs { Key = K.F7 };
        Assert.True(local.Matches(key));
        Assert.False(registry.Shortcut(null!, key, ShortcutScope.Named("test.local", true)));
        Assert.NotNull(store.Warning(local, [new(K.A)]));
        registry.Activate(new PluginEntry("two", "Two", () => new LocalPlugin()), Path.GetTempPath());
        Assert.False(registry.HasCommand("two.action"));
        Assert.Same(local, Assert.Single(registry.Shortcuts));
    }

    [Fact]
    public void DownloadAndDuplicateHaveSeparateMapShortcuts()
    {
        var map = keys.Values.Where(b => b.Scope.Overlaps(ShortcutScope.Editing));
        var key = new KeyEventArgs { Key = K.D, KeyModifiers = KeyModifiers.Control };
        Assert.Equal("files.download", Assert.Single(map, b => b.Matches(key)).Id);
        var duplicate = new KeyEventArgs
        {
            Key = K.D,
            KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift,
        };
        Assert.Equal("editing.duplicate", Assert.Single(map, b => b.Matches(duplicate)).Id);
    }

    [Fact]
    public void DefaultCollisionsDoNotBlockOtherChanges()
    {
        var other = new Shortcut("test.other", "Test", "Other", ShortcutScope.Editing, [new(K.W)]);
        var combined = new KeybindStore(keys.Values.Append(other));
        Assert.Null(combined.Warning(keys["Point"], [new(K.J)]));
        Assert.NotNull(combined.Warning(other, [new(K.N)]));
        Assert.Null(combined.Warning(other, [new(K.F10)]));
    }

    [Fact]
    public void MapShortcutsRespectModifiersAndKeepSearchInPresets()
    {
        var save = new KeyEventArgs { Key = K.S, KeyModifiers = KeyModifiers.Control };
        Assert.True(keys["Save"].Matches(save));
        Assert.False(keys["Export"].Matches(save));
        Assert.False(keys["Select"].Matches(save));
        var find = new KeyEventArgs { Key = K.F, KeyModifiers = KeyModifiers.Control };
        foreach (var id in new[] { "Find", "search.local" })
            Assert.Same(
                keys[id],
                Assert.Single(keys.Values, b => b.Scope.Overlaps(keys[id].Scope) && b.Matches(find))
            );
        Assert.True(keys["search.local"].Scope.Overlaps(ShortcutScope.Map));
        Assert.False(keys["Find"].Scope.Overlaps(ShortcutScope.Map));
        foreach (var tool in new[] { "Select", "Point", "Way", "Area" })
            Assert.Contains(tool, keys.Keys);
    }

    [Theory]
    [InlineData(K.Up)]
    [InlineData(K.Down)]
    [InlineData(K.Left)]
    [InlineData(K.Right)]
    public void ArrowsNudgeTheSelectionAndAltIncreasesTheStep(K direction)
    {
        var arrow = new KeyEventArgs { Key = direction };
        var large = new KeyEventArgs { Key = direction, KeyModifiers = KeyModifiers.Alt };
        var map = keys.Values.Where(b => b.Scope.Overlaps(ShortcutScope.Map));
        var nudge = Assert.Single(map, b => b.Matches(arrow));
        var more = Assert.Single(map, b => b.Matches(large));
        Assert.Equal($"Nudge{direction}", nudge.Id);
        Assert.Equal($"Nudge{direction}More", more.Id);
        Assert.Equal(ShortcutScope.Editing, nudge.Scope);
        Assert.Equal(ShortcutScope.Editing, more.Scope);
    }

    [Fact]
    public void ConflictsFollowDispatchContextsAndIncludeAlternates()
    {
        Assert.NotNull(store.Warning(keys["Find"], [new(K.J)]));
        Assert.Null(store.Warning(keys["Point"], [new(K.J)]));
        Assert.Null(store.Warning(keys["Finish"], [new(K.Enter)]));
        Assert.Null(store.Warning(keys["Find"], [new(K.S, KeyModifiers.Control)]));
        Assert.Contains("Save as", store.Warning(keys["Discard"], [new(K.S, KeyModifiers.Control)]));
        Assert.Contains(
            "Redo",
            store.Warning(keys["World"], [new(K.Z, KeyModifiers.Control | KeyModifiers.Shift)])
        );
        Assert.NotNull(store.Warning(keys["Redo"], [new(K.F3), new(K.F3)]));
        Assert.NotNull(store.Warning(keys["Point"], [new(K.LeftCtrl)]));
    }

    [Fact]
    public void CustomKeysRoundTripAndCanResetIndividuallyOrTogether()
    {
        var path = Path.GetTempFileName();
        try
        {
            var custom = new Chord(K.F6, KeyModifiers.Alt | KeyModifiers.Shift);
            Assert.Null(store.Save(path, keys["Redo"], [keys["Redo"].Defaults[0], custom]));
            Assert.Null(store.Save(path, keys["Point"], [new(K.J)]));
            Assert.NotNull(store.Save(path, keys["Way"], [new(K.J)]));
            keys["Point"].Set(keys["Point"].Defaults);
            keys["Redo"].Set(keys["Redo"].Defaults);
            Assert.True(store.Load(path));
            Assert.Equal("J", keys["Point"].Keys);
            Assert.True(
                keys["Redo"].Matches(new KeyEventArgs { Key = custom.Key, KeyModifiers = custom.Modifiers })
            );
            Assert.Equal("Ctrl+Y / Alt+Shift+F6", keys["Redo"].Keys);
            Assert.Null(store.Save(path, keys["Point"]));
            Assert.True(store.Load(path));
            Assert.False(keys["Point"].Modified);
            Assert.True(keys["Redo"].Modified);
            Assert.Null(store.Save(path));
            Assert.True(store.Load(path));
            Assert.All(keys.Values, b => Assert.False(b.Modified));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Point":null}""")]
    [InlineData("""{"Point":[{"Key":"A"}]}""")]
    [InlineData("""{"Point":[{"Key":"LeftCtrl"}]}""")]
    [InlineData("""{"Point":[{"Key":"NotAKey"}]}""")]
    public void InvalidFilesUseDefaults(string data)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, data);
            Assert.False(store.Load(path));
            Assert.Equal("1 / N", keys["Point"].Keys);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FailedWriteDoesNotChangeRunningShortcuts()
    {
        var path = Path.GetTempFileName();
        try
        {
            Assert.NotNull(store.Save(Path.Combine(path, "invalid"), keys["Point"], [new(K.F2)]));
            Assert.Equal("1 / N", keys["Point"].Keys);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
