using System.Xml.Linq;
using Avalonia.Media;

namespace AtlasForge;

/// <summary>A shared icon name or plugin-owned SVG path. Pass it to Ui.Icon, Ui.Btn, CommandButton or Settings.</summary>
public sealed class UiIcon
{
    internal string? Data { get; }

    /// <summary>Stable name for the artwork.</summary>
    public string Id { get; }

    internal UiIcon(string id, string? data = null)
    {
        Id = id;
        Data = data;
    }

    /// <summary>Use a shared icon by file name without the extension.</summary>
    public static implicit operator UiIcon(string id) => new(id);

    StreamGeometry? geometry;

    internal StreamGeometry Geometry() =>
        geometry ??= Data == null ? IconAssets.Geometry(Id) : StreamGeometry.Parse(Data);
}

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
        return ReadPath(stream);
    }

    internal static string ReadPath(Stream stream)
    {
        var svg = XElement.Load(stream);
        var path = svg.Elements(svg.Name.Namespace + "path").Single();
        return (string?)path.Attribute("d") ?? throw new InvalidDataException("Missing SVG path data.");
    }
}
