using System.Xml.Linq;
using Avalonia.Media;

namespace AtlasForge;

internal static class IconAssets
{
    // Shared only by controls on the UI thread. Parse each icon on first use.
    private static readonly Dictionary<string, StreamGeometry> Cache = new(StringComparer.Ordinal);

    public static StreamGeometry Geometry(string name)
    {
        if (Cache.TryGetValue(name, out var geometry))
            return geometry;
        geometry = StreamGeometry.Parse(ReadPath(name));
        Cache.Add(name, geometry);
        return geometry;
    }

    internal static string ReadPath(string name)
    {
        using var stream = typeof(IconAssets).Assembly.GetManifestResourceStream(
            $"AtlasForge.Icons.{name}.svg"
        ) ?? throw new FileNotFoundException($"Missing icon: {name}.svg");
        var svg = XElement.Load(stream);
        var path = svg.Elements(svg.Name.Namespace + "path").Single();
        return (string?)path.Attribute("d")
            ?? throw new InvalidDataException($"Missing path data in {name}.svg");
    }
}
