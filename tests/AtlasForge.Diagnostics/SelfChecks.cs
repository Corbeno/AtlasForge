using Avalonia;

namespace AtlasForge;

static partial class Checks
{
    public static async Task VerifyUpdater()
    {
        var temp = Path.Combine(Path.GetTempPath(), "AtlasForge-" + Guid.NewGuid());
        Environment.SetEnvironmentVariable("ATLASFORGE_DATA", temp);
        foreach (var source in new[] { PresetStore.Schema, PresetStore.Brands })
        {
            var file = source.LocalFile;
            try
            {
                var latest = await PresetStore.Check(source, "latest", default);
                var fresh = await PresetStore.Install(latest, file, default);
                var loaded = PresetStore.Load();
                if (
                    source.Installed(fresh) != latest.Version
                    || source.Installed(loaded) != latest.Version
                    || !File.Exists(file)
                )
                    throw new InvalidDataException("Cached catalog did not activate.");
                var before = File.ReadAllBytes(file);
                try
                {
                    PresetStore.Import([1, 2, 3], latest, file, default);
                    throw new Exception("Checksum mismatch was accepted.");
                }
                catch (InvalidDataException) { }
                if (!before.SequenceEqual(File.ReadAllBytes(file)))
                    throw new InvalidDataException("Invalid update replaced good data.");
                File.WriteAllBytes(file, [1, 2, 3]);
                if (source.Installed(PresetStore.Load()) != source.Installed(PresetStore.Bundled))
                    throw new InvalidDataException("Fallback failed.");
                Program.Log(
                    $"Update checks passed · downloaded {latest.Version}, verified SHA-512, loaded cache, rejected bad checksum and recovered damaged cache."
                );
            }
            finally
            {
                if (File.Exists(file))
                    File.Delete(file);
                if (Directory.Exists(Path.GetDirectoryName(file)))
                    Directory.Delete(Path.GetDirectoryName(file)!);
                if (Directory.Exists(temp))
                    Directory.Delete(temp);
            }
        }
    }

    static void Verify()
    {
        void Require(bool ok, string msg)
        {
            if (!ok)
                throw new Exception(msg);
        }
        var c = new Camera { Size = new(1280, 800), Zoom = 17.6 };
        var pixel = new Point(320, 74);
        var anchor = c.World(pixel);
        c.ZoomAt(pixel, 3);
        Require((anchor - c.World(pixel)).ToVector().Length < 1e-7, "Zoom drift");
        Require(Tile.Across(c.View).All(t => t.Bounds.Intersects(c.View)), "Tile selection");
        var d = new Document();
        var a = new Feature(Key.N(101), 7, anchor, [], null);
        var b = new Feature(Key.N(102), 2, anchor + new Point(20, 0), [], null);
        var way = new Feature(new(Kind.Way, 101), 3, default, [101, 102], new() { { "highway", "path" } });
        var rel = new Feature(
            new(Kind.Relation, 101),
            2,
            default,
            [],
            new() { { "type", "route" } },
            [new(way.Key, "forward")]
        );
        d.Merge([a, b, way, rel]);
        var moved = a with { Position = anchor + new Point(0, 30) };
        d.Commit([moved]);
        d.Merge([a, b]);
        Require(
            d.Index.Shapes[way.Key].Points[0] == moved.Position,
            "Shared geometry or overlapping download"
        );
        d.History(false);
        Require(d.Changes == 0 && d.Find(a.Key) == a, "Undo movement");
        d.History(true);
        Require(d.Find(a.Key)?.Position == moved.Position, "Redo movement");
        var n = d.Node(anchor + new Point(20, 30));
        var area = d.Way([101, 102, n.Key.Id, 101], true);
        d.Commit([n, area]);
        Require(d.Index.Pick(n.Position, 0.1)?.Data.Key == n.Key, "Vertex picking");
        Require(d.Index.Pick(anchor + new Point(15, 23), 0.1) == null, "Ignore area fill");
        Require(d.Index.Pick(anchor + new Point(10, 30), 0.1)?.Data.Key == area.Key, "Area edge");
        d.History(false);
        Require(!d.Index.Shapes.ContainsKey(area.Key) && !d.Items.ContainsKey(n.Key), "Atomic drawing undo");
        d.History(true);
        d.Commit([
            area with
            {
                Tags = new Dictionary<string, string>() { { "name", "A & B <park>" }, { "area", "yes" } },
            },
        ]);
        var isolated = a with { Key = Key.N(103) };
        d.Merge([isolated]);
        d.Commit([], isolated);
        d.Merge([isolated]);
        Require(d.Find(isolated.Key) == null, "Deletion was resurrected");
        using var xml = new MemoryStream();
        Osm.Write(xml, d.Snapshot(false), false);
        xml.Position = 0;
        var reopened = new Document();
        reopened.Merge(Osm.Read(xml));
        Require(
            reopened.Changes == 4
                && reopened.Find(area.Key)?.Get("name") == "A & B <park>"
                && reopened.Find(rel.Key)?.Members[0].Role == "forward"
                && reopened.Allocate() < area.Key.Id,
            "XML round trip"
        );
        using var osc = new MemoryStream();
        Osm.Write(osc, reopened.Snapshot(true), true);
        osc.Position = 0;
        var root = System.Xml.Linq.XDocument.Load(osc).Root!;
        Require(
            root.Name == "osmChange"
                && root.Element("create")!.Elements().Count() == 2
                && root.Element("modify")!.Element("node")!.Attribute("version")!.Value == "7"
                && root.Element("delete")!.Element("node")!.Attribute("id")!.Value == "103",
            "Change export"
        );
        Require(d.Index.Shapes[a.Key].Shared, "Shared node style");
        var purpose = Cartography.For(way);
        Require(purpose.Dash > 0 && purpose.Outer > purpose.Width, "Path casing and dash");
        Require(
            Cartography
                .For(way with { Tags = new Dictionary<string, string>() { { "highway", "primary" } } })
                .Color == 0xf99806,
            "iD primary palette"
        );
        var overview = new Camera { Size = new(1070, 804) };
        overview.ZoomAt(new Point(535, 402), -25);
        Require(
            overview.Zoom == overview.WorldZoom && overview.View.Width >= Mercator.World - 1,
            "World extent"
        );
        var tiles = Raster.Visible(overview.View, 2).ToArray();
        Require(
            tiles.Length == 16
                && tiles.Distinct().Count() == 16
                && tiles.All(t => t.X is >= 0 and < 4 && t.Y is >= 0 and < 4),
            "Raster bounds"
        );
        using var input = new MemoryStream(
            """{"elements":[{"type":"node","id":9999999999,"lat":41,"lon":-87,"version":8,"tags":{"name":"Point"}},{"type":"way","id":1,"nodes":[9999999999,2]},{"type":"relation","id":2,"members":[{"type":"way","ref":1,"role":"outer"}]}]}"""u8.ToArray()
        );
        var parsed = Osm.ReadJson(input);
        Require(
            parsed.Count == 3
                && parsed[0].Version == 8
                && parsed[0].Get("name") == "Point"
                && parsed[1].Nodes[0] == 9999999999
                && parsed[2].Members[0].Role == "outer",
            "JSON transport"
        );
        var layout = new LabelLayout();
        Label first = new(Key.N(20), c.Center, "Central", 2);
        Label other = new(Key.N(21), c.Center + new Point(3, 0), "Central", 2);
        Mesh batch = new(c.View, [], [], [], [first, other]);
        layout.Update(c, 1, [batch], _ => new(60, 14));
        Require(layout.Accepted.Single() == first, "Duplicate suppression");
        var original = c.Screen(first.Position);
        c.Center += new Point(125 / c.Scale, 0);
        layout.Update(c, 1, [batch], _ => new(60, 14));
        Require(
            layout.Updates == 1
                && Math.Abs(original.X - c.Screen(layout.Accepted.Single().Position).X - 125) < 0.001,
            "Pan translation"
        );
        c.Center += new Point(120 / c.Scale, 0);
        layout.Update(c, 2, [batch with { Labels = [other with { Key = Key.N(5) }, first] }], _ =>
            new(60, 14)
        );
        Require(
            layout.Updates == 2 && layout.Accepted.Single() == first,
            "Label retention across pan and merge"
        );
        VerifyPresets();
        Program.Log("All core checks passed.");
    }

    static void VerifyPresets()
    {
        static void Check(bool ok, string name)
        {
            if (!ok)
                throw new InvalidDataException("Preset test failed · " + name);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var c = PresetStore.Bundled;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Program.Log(
            $"Bundled catalog loaded in {elapsed.TotalMilliseconds:F1} ms, allocated {bytes:N0} bytes"
        );
        var point = new Feature(
            Key.N(-1),
            0,
            default,
            [],
            new() { { "name", "Atlas" }, { "custom", "keep" } }
        );
        var cafe = c.Presets["amenity/cafe"];
        Check(
            c.Search("point", "café").First() == cafe && c.Search("point", "espresso").Contains(cafe),
            "terms"
        );
        Check(c.Search("line", "highway=residential").First().Id == "highway/residential", "tags");
        Check(c.Search("line", "residential street").First().Id == "highway/residential", "alias");
        Check(
            c.Search("line", "").All(p => p.Geometry.Contains("line") && !p.Id.StartsWith('@')),
            "line geometry"
        );
        Check(c.Search("vertex", "").Any(p => p.Id == "highway/traffic_signals"), "vertex");
        var tags = c.Change(point, "point", null, cafe);
        Check(
            tags["amenity"] == "cafe"
                && tags["name"] == "Atlas"
                && !tags.ContainsKey("building")
                && c.Match("point", tags) == cafe,
            "point"
        );
        var area = new Feature(new(Kind.Way, -2), 0, default, [1, 2, 3, 1], new() { { "area", "yes" } });
        Check(c.Change(area, "area", null, c.Presets["building"])["building"] == "yes", "wildcard");
        Check(c.Change(area, "area", null, cafe)["building"] == "yes", "geometry default");
        var sidewalk = c.Presets["highway/footway/sidewalk"];
        var line = area with
        {
            Nodes = [1, 2],
            Tags = new Dictionary<string, string>() { { "name", "Street" }, { "custom", "keep" } },
        };
        var first = c.Change(line, "line", null, sidewalk);
        Check(
            first["highway"] == "footway"
                && first["footway"] == "sidewalk"
                && c.Match("line", first) == sidewalk,
            "composite preset"
        );
        var second = c.Change(line with { Tags = first }, "line", sidewalk, c.Presets["highway/residential"]);
        Check(
            second["highway"] == "residential"
                && !second.ContainsKey("footway")
                && second["custom"] == "keep",
            "replace"
        );
        Check(
            FormField.For(c, cafe, "point", tags).Any(f => f.Key == "cuisine" && f.Options.Contains("pizza")),
            "field options"
        );
        var count = 0;
        foreach (var p in c.Presets.Values.Where(p => p.Searchable))
        {
            if (p.Geometry.Any(g => g != "relation"))
                count++;
            foreach (var geometry in p.Geometry)
            {
                var shape =
                    geometry == "area" ? area
                    : geometry == "line" ? line
                    : point;
                var changed = c.Change(shape, geometry, null, p);
                Check(
                    changed.Values.All(v => v != "*")
                        && (shape == area || changed.GetValueOrDefault("custom") == "keep"),
                    p.Id
                );
                var fields = FormField.For(c, p, geometry, changed).ToArray();
                Check(
                    fields.Select(f => f.Key).Distinct().Count() == fields.Length,
                    "unique fields for " + p.Id
                );
            }
        }
        Program.Log(
            $"Preset schema {c.Version} · {c.Presets.Count} definitions · {count} searchable on nodes and ways · {c.Fields.Count} fields"
        );
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var coffee = c.Search("point", "Starbucks").First();
        Check(coffee.Parent == cafe && coffee.Add["brand:wikidata"] == "Q37158", "brand type");
        Check(c.Search("area", "starbucks canada", BrandIndex.Group).Contains(coffee), "NSI aliases");
        Check(c.Search("point", "brand:wikidata=Q37158").Contains(coffee), "brand QID");
        Check(
            c.Search("point", "Kentucky Fried Chicken").Any(b => b.Name == "KFC"),
            "alternative brand names"
        );
        Check(c.Search("point", "mcdonalds").First().Name == "McDonald's", "punctuation");
        Check(
            c.Search("point", "Starbucks", country: "jp").First().Add["name"] == "スターバックス",
            "localized brand"
        );
        var fr = c.Search("point", "McDonald's", country: "FR").First();
        Check(
            fr.Name == "McDonald's (France)" && c.Change(point, "point", null, fr)["name"] == "Atlas",
            "name preservation"
        );
        Check(c.Search("point", "Walmart").First().Add.ContainsKey("shop"), "store before sign");
        Check(!c.Search("line", "Starbucks").Contains(coffee), "brand geometry");
        Program.Log($"Nine brand searches took {timer.ElapsedMilliseconds} ms");
        var branded = c.Change(point, "point", null, coffee);
        Check(
            branded["name"] == "Starbucks"
                && branded["takeaway"] == "yes"
                && c.Match("point", branded) == coffee,
            "brand identity"
        );
        Check(
            c.Match(
                "point",
                new Dictionary<string, string>() { ["name"] = "Starbucks", ["amenity"] = "cafe" }
            ) == cafe,
            "no brand by name alone"
        );
        branded["addr:street"] = "Main";
        branded["opening_hours"] = "24/7";
        branded["brand:wikipedia"] = "en:Starbucks";
        var burger = c.Search("point", "Burger King").First();
        var swapped = c.Change(point with { Tags = branded }, "point", coffee, burger);
        Check(
            swapped["brand:wikidata"] == "Q177054"
                && swapped["amenity"] == "fast_food"
                && swapped["addr:street"] == "Main"
                && swapped["opening_hours"] == "24/7"
                && !swapped.ContainsKey("official_name")
                && !swapped.ContainsKey("brand:wikipedia"),
            "rebranding"
        );
        var plain = c.Change(point with { Tags = swapped }, "point", burger, cafe);
        Check(
            !plain.ContainsKey("brand") && !plain.ContainsKey("brand:wikidata") && plain["custom"] == "keep",
            "remove brand"
        );
        int cases = 0;
        foreach (var b in c.Brands.All)
        {
            foreach (var geometry in b.Geometry)
            {
                var shape =
                    geometry == "area" ? area
                    : geometry == "line" ? line
                    : point;
                var changes = c.Change(
                    shape with
                    {
                        Tags = new Dictionary<string, string>(),
                    },
                    geometry,
                    null,
                    b
                );
                Check(
                    b.Add.All(t => changes.GetValueOrDefault(t.Key) == t.Value)
                        && !changes.ContainsValue("*"),
                    b.Id
                );
                cases++;
            }
        }
        Program.Log(
            $"NSI {c.Brands.Version} · {c.Brands.All.Length} brands · {cases} geometry checks passed"
        );
    }
}
