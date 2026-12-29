namespace AtlasForge.Tests;

public class DockTests
{
    [Fact]
    public void RestoringGroupsKeepsOneFloatingOwnerAndAnIndependentDockPosition()
    {
        var preferences = new PluginPreferences(null);
        var layout = new Editor.DockLayout([], []);
        foreach (var id in new[] { "a", "b", "c" })
            layout.Floating[id] = new(40, 60, 400, 500);
        layout.FloatingGroups.Add(new() { Panels = ["a", "b", "a", "missing"], Active = "b" });
        layout.FloatingGroups.Add(new() { Panels = ["b", "c"] });
        var rows = layout.Stack(DockSide.Right);
        rows.Add(new() { Panels = ["b", "b"] });
        Assert.Null(preferences.Set("atlas.workspace", layout));

        var saved = Editor.DockLayout.Read(preferences);
        var group = Assert.Single(saved.FloatingGroups);
        Assert.Equal(["a", "b"], group.Panels);
        Assert.Equal("b", group.Active);
        Assert.Equal(["b"], saved.RowFor("b", DockSide.Right).Panels);
        saved.LeaveFloatingGroup("b");
        Assert.Empty(saved.FloatingGroups);
        Assert.True(saved.IsFloating("a", new(DockSide.Left)));
    }

    [Fact]
    public void InsertAroundVisibleTabsWithoutDiscardingHiddenPanels()
    {
        var row = new Editor.DockRow { Home = true };
        row.InsertTab("c", ["a", "b"], "b", true);
        Assert.Equal(["a", "c", "b"], row.Panels);
        row.InsertTab("a", ["b"], "b", false);
        Assert.Equal(["c", "b", "a"], row.Panels);
        Assert.True(row.Rank("new") > row.Rank("a"));
    }

    [Theory]
    [InlineData(10, 10, DockSide.Left)]
    [InlineData(950, 250, DockSide.Right)]
    [InlineData(400, 470, DockSide.Bottom)]
    [InlineData(500, 250, null)]
    [InlineData(-1, 80, null)]
    [InlineData(500, 501, null)]
    public void OnlyHighlightedEdgesAcceptDrops(double x, double y, DockSide? side)
    {
        var matches = Enum.GetValues<DockSide>()
            .Where(edge => Editor.DockArea(new(1000, 500), edge, 0, 0).Contains(new Avalonia.Point(x, y)));
        Assert.Equal(side, matches.Cast<DockSide?>().SingleOrDefault());
    }

    [Fact]
    public void FloatingPanelFitsRemainingScaledMonitor()
    {
        var saved = new Editor.FloatingBounds(3300, -900, 1600, 1200);
        var fitted = saved.Fit(new(-1920, 20, 1920, 1080), 1.5);
        Assert.InRange(fitted.X, -1920, -500);
        Assert.Equal(20, fitted.Y);
        Assert.True(fitted.X + fitted.Width * 1.5 <= 0);
        Assert.True(fitted.Y + fitted.Height * 1.5 <= 1100);
    }

    [Fact]
    public void StackOrderAndProportionsSurviveRestart()
    {
        var preferences = new PluginPreferences(null);
        var layout = new Editor.DockLayout([], []);
        var rows = layout.Stack(DockSide.Right);
        rows[0].Weight = .65;
        rows.Insert(0, new() { Weight = .35, Panels = ["a", "b"] });
        Assert.Null(preferences.Set("atlas.workspace", layout));
        var restored = Editor.DockLayout.Read(preferences);
        var stack = restored.Stack(DockSide.Right);
        Assert.Same(stack[0], restored.RowFor("a", DockSide.Right));
        Assert.Same(stack[0], restored.RowFor("b", DockSide.Right));
        Assert.Same(stack[1], restored.RowFor("new", DockSide.Right));
        Assert.Equal(.35, stack[0].Weight);
        Assert.Equal(.65, stack[1].Weight);
        Assert.Single(restored.Stack(DockSide.Left));
    }

    [Fact]
    public void ExplicitDockOverridesFloatingDefaultEvenOnFallbackEdge()
    {
        var defaults = new DockDefaults(DockSide.Right, Floating: true);
        var layout = new Editor.DockLayout([], []);
        Assert.True(layout.IsFloating("test", defaults));
        layout.Positions["test"] = DockSide.Right;
        Assert.False(layout.IsFloating("test", defaults));
        layout.Floating["test"] = new(10, 20, 420, 360);
        Assert.True(layout.IsFloating("test", defaults));
    }

    [Fact]
    public void LayoutSurvivesRestartAndRejectsInvalidEntries()
    {
        var path = Path.GetTempFileName();
        try
        {
            var preferences = new PluginPreferences(path);
            var layout = new Editor.DockLayout(
                new() { ["test"] = DockSide.Bottom, ["bad"] = (DockSide)99 },
                new() { [DockSide.Bottom] = 270, [DockSide.Left] = -1 }
            );
            layout.Floating["test"] = new(-1200, 40, 380, 610);
            Assert.Null(preferences.Set("atlas.workspace", layout));
            var restored = Editor.DockLayout.Read(new(path));
            Assert.Equal(DockSide.Bottom, restored.Position("test", DockSide.Right));
            Assert.Equal(DockSide.Left, restored.Position("bad", DockSide.Left));
            Assert.Equal(DockSide.Right, restored.Position("new", DockSide.Right));
            Assert.Equal(layout.Floating["test"], restored.Floating["test"]);
            Assert.Equal(270, restored.Size(DockSide.Bottom));
            Assert.Equal(320, restored.Size(DockSide.Left));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
