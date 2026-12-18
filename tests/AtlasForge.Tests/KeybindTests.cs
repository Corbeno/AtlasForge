using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge.Tests;

public class KeybindTests
{
    [Fact]
    public void MapShortcutsRespectModifiersAndKeepSearchInPresets()
    {
        var save = new KeyEventArgs { Key = K.S, KeyModifiers = KeyModifiers.Control };
        Assert.True(Keybinds.Save.Matches(save));
        Assert.False(Keybinds.Export.Matches(save));
        Assert.False(Keybinds.Select.Matches(save));
        var find = new KeyEventArgs { Key = K.F, KeyModifiers = KeyModifiers.Control };
        Assert.Same(Keybinds.Find, Assert.Single(Keybinds.All, b => b.Matches(find)));
        foreach (var tool in Enum.GetValues<Tool>())
            Assert.Contains(Keybinds.ForTool(tool), Keybinds.All);
    }

    [Fact]
    public void ConflictsFollowDispatchContextsAndIncludeAlternates()
    {
        Assert.NotNull(KeybindStore.Warning(Keybinds.Find, [new(K.J)]));
        Assert.Null(KeybindStore.Warning(Keybinds.Point, [new(K.J)]));
        Assert.Null(KeybindStore.Warning(Keybinds.Finish, [new(K.Enter)]));
        Assert.Null(KeybindStore.Warning(Keybinds.Find, [new(K.S, KeyModifiers.Control)]));
        Assert.Contains("Save as", KeybindStore.Warning(Keybinds.Discard, [new(K.S, KeyModifiers.Control)]));
        Assert.Contains(
            "Redo",
            KeybindStore.Warning(Keybinds.World, [new(K.Z, KeyModifiers.Control | KeyModifiers.Shift)])
        );
        Assert.NotNull(KeybindStore.Warning(Keybinds.Redo, [new(K.F3), new(K.F3)]));
        Assert.NotNull(KeybindStore.Warning(Keybinds.Point, [new(K.LeftCtrl)]));
    }

    [Fact]
    public void CustomKeysRoundTripAndCanResetIndividuallyOrTogether()
    {
        var path = Path.GetTempFileName();
        try
        {
            var custom = new Chord(K.F6, KeyModifiers.Alt | KeyModifiers.Shift);
            Assert.Null(KeybindStore.Save(path, Keybinds.Redo, [Keybinds.Redo.Defaults[0], custom]));
            Assert.Null(KeybindStore.Save(path, Keybinds.Point, [new(K.J)]));
            Assert.NotNull(KeybindStore.Save(path, Keybinds.Way, [new(K.J)]));
            Keybinds.Point.Set(Keybinds.Point.Defaults);
            Keybinds.Redo.Set(Keybinds.Redo.Defaults);
            Assert.True(KeybindStore.Load(path));
            Assert.Equal("J", Keybinds.Point.Keys);
            Assert.True(
                Keybinds.Redo.Matches(new KeyEventArgs { Key = custom.Key, KeyModifiers = custom.Modifiers })
            );
            Assert.Equal("Ctrl+Y / Alt+Shift+F6", Keybinds.Redo.Keys);
            Assert.Null(KeybindStore.Save(path, Keybinds.Point));
            Assert.True(KeybindStore.Load(path));
            Assert.False(Keybinds.Point.Modified);
            Assert.True(Keybinds.Redo.Modified);
            Assert.Null(KeybindStore.Save(path));
            Assert.True(KeybindStore.Load(path));
            Assert.All(Keybinds.All, b => Assert.False(b.Modified));
        }
        finally
        {
            File.Delete(path);
            KeybindStore.Load(path);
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
            Assert.False(KeybindStore.Load(path));
            Assert.Equal("1 / N", Keybinds.Point.Keys);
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
            Assert.NotNull(KeybindStore.Save(Path.Combine(path, "invalid"), Keybinds.Point, [new(K.F2)]));
            Assert.Equal("1 / N", Keybinds.Point.Keys);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
