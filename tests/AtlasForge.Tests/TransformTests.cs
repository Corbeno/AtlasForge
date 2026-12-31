namespace AtlasForge.Tests;

public class TransformTests
{
    static MenuSelection Selection()
    {
        var doc = new Document();
        var way = new Key(Kind.Way, 7);
        doc.Merge([
            new(Key.N(1), 1, new(10, 20), [], null),
            new(Key.N(2), 1, new(30, 20), [], null),
            new(way, 1, default, [1, 2], null),
        ]);
        return new(doc, [way, Key.N(1)]);
    }

    [Theory]
    [InlineData(false, 0, 1, 9, 21)]
    [InlineData(true, 0, 1, 20, 10)]
    public void GestureCommitsExactlyThePreviewOnce(
        bool rotate,
        double x,
        double y,
        double finalX,
        double finalY
    )
    {
        var selection = Selection();
        var doc = selection.Document;
        var edit = new TransformEdit(selection);
        var nodes = edit.Nodes();
        var pivot = new Point(20, 20);
        var project = TransformEdit.Projection(
            rotate,
            pivot,
            pivot + new Point(1, 0),
            pivot + new Point(x, y)
        );
        using (var motion = new Motion(doc, nodes))
        {
            motion.Update(project);
            Assert.Equal(2, motion.PreviewPoints.Count());
            Assert.Equal(new Point(finalX, finalY), motion.Positions[1]);
            Assert.False(doc.Dirty);
            edit.ApplyPreview(nodes, project);
        }
        edit.Apply("transform");
        Assert.Equal(new Point(finalX, finalY), doc.Items[Key.N(1)].Position);
        Assert.Equal(1, doc.UndoCount);
        doc.History(false);
        Assert.Equal(new Point(10, 20), doc.Items[Key.N(1)].Position);
    }

    [Fact]
    public void ScalingUsesTheSharedCenterAndMovesEachVertexOnce()
    {
        var selection = Selection();
        var edit = new TransformEdit(selection);
        edit.Scale(1.1);
        edit.Apply("transform");
        Assert.Equal(new Point(9, 20), selection.Document.Items[Key.N(1)].Position);
        Assert.Equal(new Point(31, 20), selection.Document.Items[Key.N(2)].Position);
    }
}
