namespace AtlasForge;

/// <summary>The menu can target unselected features without raising SelectionChanged.</summary>
public sealed class MenuSelection
{
    public Document Document { get; }

    /// <summary>Selected keys in user order.</summary>
    public readonly IReadOnlyList<Key> Keys;

    public bool Single => Keys.Count == 1;

    public Feature First => Document.Items[Keys[0]];

    /// <summary>Ways containing the first selected node.</summary>
    public IEnumerable<Feature> ParentWays =>
        Document.Users(Keys[0]).Where(k => k.Type == Kind.Way).Select(k => Document.Items[k]);

    /// <summary>Document revision when facts were computed.</summary>
    public readonly long Revision;

    /// <summary>Insertion distance from a segment in world units.</summary>
    public double EdgeRadius { get; internal set; }

    /// <summary>True for a selection of fully loaded nodes and ways only.</summary>
    public bool Objects => Complete && Relations == 0;

    public readonly int Nodes;

    public readonly int Ways;

    public readonly int Closed;

    /// <summary>Selected area ways, excluding relations.</summary>
    public readonly int Areas;

    /// <summary>True if any selected node or way belongs to a relation.</summary>
    public readonly bool HasParents;

    /// <summary>True if a multipolygon or one of its members is selected.</summary>
    public readonly bool HasMultipolygon;

    /// <summary>True for at least one selected node on a way.</summary>
    public readonly bool HasVertex;

    /// <summary>True for at least one selected node shared by distinct ways.</summary>
    public readonly bool HasJunction;

    /// <summary>True if every selected node and way has indexed geometry.</summary>
    public readonly bool Complete = true;

    public int Relations => Keys.Count - Nodes - Ways;

    internal MenuSelection(Document doc, IReadOnlyList<Key> keys)
    {
        Document = doc;
        Keys = keys;
        Revision = doc.Revision;
        foreach (var key in keys)
        {
            if (key.Type == Kind.Relation)
            {
                HasMultipolygon |= doc.Find(key)?.Get("type") == "multipolygon";
                continue;
            }
            if (key.Type == Kind.Node)
                Nodes++;
            else
                Ways++;
            foreach (var parent in doc.Users(key))
            {
                if (parent.Type != Kind.Relation)
                    continue;
                HasParents = true;
                HasMultipolygon |= doc.Find(parent)?.Get("type") == "multipolygon";
            }
            if (!doc.Index.Shapes.TryGetValue(key, out var shape))
            {
                Complete = false;
                continue;
            }
            if (shape.Data.Closed)
                Closed++;
            if (shape.IsArea)
                Areas++;
            HasVertex |= shape.WayUses > 0;
            if (!HasJunction && shape.Shared)
                HasJunction = doc.IsJunction(key);
        }
    }
}

public sealed partial class EditingPlugin
{
    MenuSelection? menuSelection;

    MenuSelection Menu
    {
        get
        {
            if (menuSelection?.Keys != editor.Selection || menuSelection.Revision != editor.Doc.Revision)
                menuSelection = new(editor.Doc, editor.Selection);
            menuSelection.EdgeRadius = EdgeRadius;
            return menuSelection;
        }
    }
}
