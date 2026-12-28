using System.Globalization;
using System.Text.Json;
using Avalonia;

namespace AtlasForge;

internal sealed record Place(string Name, string Context, string Kind, Rect Bounds, Point Location)
{
    internal void Fit(Camera camera)
    {
        camera.Center = Bounds.Center;
        var scale = Math.Min(camera.Size.Width / Bounds.Width, camera.Size.Height / Bounds.Height);
        camera.Zoom = Math.Min(
            MapDefaults.DetailZoom,
            MapDefaults.ReferenceZoom + Math.Log2(scale * MapDefaults.FitPaddingFactor)
        );
        camera.Constrain();
    }

    static bool Valid(double lon, double lat) => Math.Abs(lon) <= 180 && Math.Abs(lat) <= 90;

    static double[]? Numbers(JsonElement value, int count)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != count)
            return null;
        var numbers = new double[count];
        for (int i = 0; i < count; i++)
            if (value[i].ValueKind != JsonValueKind.Number || !value[i].TryGetDouble(out numbers[i]))
                return null;
        return numbers;
    }

    static Place? Read(JsonElement feature)
    {
        if (
            feature.ValueKind != JsonValueKind.Object
            || !feature.TryGetProperty("properties", out var p)
            || p.ValueKind != JsonValueKind.Object
            || !feature.TryGetProperty("geometry", out var geometry)
            || geometry.ValueKind != JsonValueKind.Object
            || !geometry.TryGetProperty("coordinates", out var coordinates)
            || Numbers(coordinates, 2) is not [var lon, var lat]
            || !Valid(lon, lat)
        )
            return null;

        var location = Mercator.Project(lat, lon);
        var bounds = new Rect(location, location);
        if (p.TryGetProperty("extent", out var extent))
        {
            // Photon orders the corners west, north, east, south.
            if (
                Numbers(extent, 4) is not [var west, var north, var east, var south]
                || !Valid(west, north)
                || !Valid(east, south)
                || west > east
                || south > north
            )
                return null;
            bounds = new Rect(Mercator.Project(north, west), Mercator.Project(south, east));
        }

        string? Field(string key) =>
            p.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        var street = string.Join(
            " ",
            new[] { Field("housenumber"), Field("street") }.Where(s => !string.IsNullOrWhiteSpace(s))
        );
        var name = Field("name") ?? (street.Length > 0 ? street : Field("postcode"));
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var context = string.Join(
            ", ",
            new[]
            {
                street,
                Field("district"),
                Field("city"),
                Field("county"),
                Field("state"),
                Field("country"),
            }
                .Where(s => !string.IsNullOrWhiteSpace(s) && s != name)
                .Distinct()
        );
        var layer = Field("type");
        var kind = layer switch
        {
            "country" or "state" or "county" or "street" => layer,
            _ => Field("osm_value") is { } value and not ("yes" or "administrative")
                ? value
                : layer ?? "place",
        };
        return new(
            name,
            context,
            CultureInfo.InvariantCulture.TextInfo.ToTitleCase(kind.Replace('_', ' ')),
            bounds,
            location
        );
    }

    internal static Place[] Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (
            root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Array
        )
            throw new JsonException();
        return features.EnumerateArray().Select(Read).OfType<Place>().Distinct().ToArray();
    }

    int Rank(string query)
    {
        if (!Name.Equals(query, StringComparison.OrdinalIgnoreCase))
            return 0;
        return Kind switch
        {
            "Country" => 4,
            "State" => 3,
            "City" or "Town" or "Village" or "Municipality" or "Hamlet" => 2,
            _ => 1,
        };
    }

    // The haversine is monotonic with distance and handles the date line.
    double DistanceKey(Point center)
    {
        const double radians = Math.PI / 180;
        var a = Mercator.Lat(center.Y) * radians;
        var b = Mercator.Lat(Location.Y) * radians;
        var dx = Math.Sin((Mercator.Lon(center.X) - Mercator.Lon(Location.X)) * radians / 2);
        var dy = Math.Sin((a - b) / 2);
        return dy * dy + Math.Cos(a) * Math.Cos(b) * dx * dx;
    }

    // Preserve Photon's text relevance for partial names and qualified addresses.
    internal static Place[] Order(IEnumerable<Place> places, string query, Point? center) =>
        places
            .OrderByDescending(p => p.Rank(query))
            .ThenBy(p => center is Point c && p.Rank(query) > 0 ? p.DistanceKey(c) : 0)
            .ToArray();
}
