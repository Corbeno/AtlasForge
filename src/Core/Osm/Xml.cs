using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Xml;

namespace AtlasForge.Core;

/// <summary>Shared OpenStreetMap conventions and data formats. Run large file operations away from the UI thread.</summary>
public static partial class Osm
{
    internal static OsmRevision? Revision(
        string? user,
        long? uid,
        DateTimeOffset? timestamp,
        long? changeset,
        bool visible
    ) =>
        user == null && uid == null && timestamp == null && changeset == null && visible
            ? null
            : new(user, timestamp, changeset, visible) { Uid = uid };

    /// <summary>Read uncompressed OSM XML into features. Merge the result into a document.</summary>
    public static List<Feature> Read(Stream stream)
    {
        using var r = XmlReader.Create(
            stream,
            new()
            {
                IgnoreComments = true,
                IgnoreWhitespace = true,
                DtdProcessing = DtdProcessing.Prohibit,
            }
        );
        var data = new List<Feature>();
        string Req(string key) =>
            r.GetAttribute(key) ?? throw new InvalidDataException($"Missing {key} on {r.Name}");
        long Id(string key) => XmlConvert.ToInt64(Req(key));
        if (r.MoveToContent() != XmlNodeType.Element || r.Name != "osm")
            throw new InvalidDataException("Expected OSM XML (.osm).");
        var refs = new List<long>();
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element || r.Depth != 1)
                continue;
            if (ElementKind(r.Name) is not { } kind)
                continue;
            var k = new Key(kind, Id("id"));
            int version = int.Parse(r.GetAttribute("version") ?? "0");
            var revision = Revision(
                r.GetAttribute("user"),
                r.GetAttribute("uid") is string uid ? XmlConvert.ToInt64(uid) : null,
                DateTimeOffset.TryParse(
                    r.GetAttribute("timestamp"),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out var time
                )
                    ? time
                    : null,
                long.TryParse(r.GetAttribute("changeset"), out var changeset) ? changeset : null,
                r.GetAttribute("visible") != "false"
            );
            string? action = r.GetAttribute("action");
            if (k.Id < 0 && action != "delete")
                action = "create";
            var node =
                kind == Kind.Node
                    ? NodePosition(
                        r.GetAttribute("lat") is string lat ? XmlConvert.ToDouble(lat) : null,
                        r.GetAttribute("lon") is string lon ? XmlConvert.ToDouble(lon) : null,
                        action == "delete" || revision?.Visible == false
                    )
                    : default;
            refs.Clear();
            List<Member>? members = null;
            Dictionary<string, string>? tags = null;
            if (!r.IsEmptyElement)
                while (r.Read() && r.Depth > 1)
                {
                    if (r.NodeType != XmlNodeType.Element)
                        continue;
                    switch (r.Name)
                    {
                        case "tag":
                            (tags ??= new())[Req("k")] = Req("v");
                            break;
                        case "nd":
                            refs.Add(Id("ref"));
                            break;
                        case "member":
                            (members ??= new()).Add(
                                new(
                                    new(ParseKind(Req("type").ToLowerInvariant()), Id("ref")),
                                    r.GetAttribute("role") ?? ""
                                )
                            );
                            break;
                    }
                }
            data.Add(
                new(k, version, node.Position, [], tags, action: action)
                {
                    // Transfer freshly allocated arrays. The reader reuses only the lists.
                    Nodes = ImmutableCollectionsMarshal.AsImmutableArray(refs.ToArray()),
                    Members =
                        members == null
                            ? []
                            : ImmutableCollectionsMarshal.AsImmutableArray(members.ToArray()),
                    Revision = revision,
                    Source = node.Source,
                }
            );
        }
        return data;
    }

    /// <summary>Read an XML file. A .gz suffix selects gzip decompression.</summary>
    public static List<Feature> Open(string path)
    {
        using var s = File.OpenRead(path);
        if (!path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            return Read(s);
        using var zip = new GZipStream(s, CompressionMode.Decompress);
        return Read(zip);
    }

    /// <summary>Write XML to a stream.</summary>
    /// <param name="stream">Writable destination.</param>
    /// <param name="items">Features from Document.Snapshot using the same diff flag.</param>
    /// <param name="diff">True for osmChange XML, false for a full OSM file.</param>
    public static void Write(Stream stream, Feature[] items, bool diff)
    {
        using var w = XmlWriter.Create(
            stream,
            new() { Indent = true, Encoding = new System.Text.UTF8Encoding(false) }
        );
        void Attr(string k, string v) => w.WriteAttributeString(k, v);
        void Num(string k, long v) => Attr(k, XmlConvert.ToString(v));
        w.WriteStartElement(diff ? "osmChange" : "osm");
        Attr("version", "0.6");
        Attr("generator", "AtlasForge");
        void WriteOne(Feature f)
        {
            w.WriteStartElement(f.Key.Type.ToString().ToLowerInvariant());
            Num("id", f.Key.Id);
            if (f.Version != 0)
                Num("version", f.Version);
            if (!diff && f.Revision is { } revision)
            {
                if (revision.User != null)
                    Attr("user", revision.User);
                if (revision.Uid is { } uid)
                    Num("uid", uid);
                if (revision.Timestamp is { } time)
                    Attr(
                        "timestamp",
                        XmlConvert.ToString(time.UtcDateTime, XmlDateTimeSerializationMode.Utc)
                    );
                if (revision.Changeset is { } changeset)
                    Num("changeset", changeset);
                if (!revision.Visible)
                    Attr("visible", "false");
            }
            if (!diff && f.Action is "modify" or "delete")
                Attr("action", f.Action);
            if (f.Key.Type == Kind.Node && f.Source is not { Latitude: null })
            {
                var lat = f.Source?.Latitude ?? Mercator.Lat(f.Position.Y);
                var lon = f.Source?.Longitude ?? Mercator.Lon(f.Position.X);
                Attr("lat", lat.ToString("F7", CultureInfo.InvariantCulture));
                Attr("lon", lon.ToString("F7", CultureInfo.InvariantCulture));
            }
            foreach (var id in f.Nodes)
            {
                w.WriteStartElement("nd");
                Num("ref", id);
                w.WriteEndElement();
            }
            foreach (var m in f.Members)
            {
                w.WriteStartElement("member");
                Attr("type", m.Ref.Type.ToString().ToLowerInvariant());
                Num("ref", m.Ref.Id);
                Attr("role", m.Role);
                w.WriteEndElement();
            }
            foreach (var (k, v) in f.Tags)
            {
                w.WriteStartElement("tag");
                Attr("k", k);
                Attr("v", v);
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        if (diff)
        {
            foreach (var op in new[] { "create", "modify", "delete" })
            {
                var group = items
                    .Where(f => f.Action == op)
                    .OrderBy(f => op == "delete" ? -(int)f.Key.Type : (int)f.Key.Type)
                    .ToArray();
                if (group.Length == 0)
                    continue;
                w.WriteStartElement(op);
                foreach (var f in group)
                    WriteOne(f);
                w.WriteEndElement();
            }
        }
        else
            foreach (var f in items.OrderBy(f => f.Key.Type))
                WriteOne(f);
        w.WriteEndElement();
    }

    /// <summary>Write an XML file through a temporary file, replacing the destination on success.</summary>
    /// <param name="path">Destination file path. A .gz suffix selects gzip compression.</param>
    /// <param name="items">Capture Document.Snapshot on the UI thread before writing.</param>
    /// <param name="diff">True for a change export. Only a successful full save should update the saved baseline.</param>
    public static void Save(string path, Feature[] items, bool diff)
    {
        var tmp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var file = File.Create(tmp))
            {
                if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                {
                    using var zip = new GZipStream(file, CompressionLevel.Fastest);
                    Write(zip, items, diff);
                }
                else
                    Write(file, items, diff);
            }
            File.Move(tmp, path, true);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}
