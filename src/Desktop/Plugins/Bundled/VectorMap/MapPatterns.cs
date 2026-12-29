using Avalonia.Media;
using SkiaSharp;

namespace AtlasForge.Rendering;

// Artwork and rule order from iD. See THIRD-PARTY.txt for source and ISC license.
internal static class MapPatterns
{
    static readonly Color Green = Color.FromArgb(77, 140, 208, 95);
    static readonly Color Field = Color.FromArgb(77, 191, 232, 63);
    static readonly Color Water = Color.FromArgb(77, 119, 211, 222);
    static readonly Color Sand = Color.FromArgb(51, 255, 255, 148);
    static readonly Color Marsh = Color.FromArgb(77, 153, 225, 170);

    internal static readonly FillPattern Trees = Tile("forest", Green);
    static readonly FillPattern Broadleaved = Tile("forest_broadleaved", Green);
    static readonly FillPattern Needleleaved = Tile("forest_needleleaved", Green);
    static readonly FillPattern Leafless = Tile("forest_leafless", Green);
    static readonly FillPattern Grass = Tile("grass", Green);
    static readonly FillPattern Meadow = Tile("grass", Field);
    static readonly FillPattern Flowers = Tile("flowers", Green);
    static readonly FillPattern Scrub = Tile("bushes", Sand);
    static readonly FillPattern Beach = Tile("dots", Sand);
    static readonly FillPattern Farmland = Tile("farmland", Field);
    static readonly FillPattern Farmyard = Tile("farmyard", Color.FromArgb(77, 245, 220, 186));
    static readonly FillPattern Orchard = Tile("orchard", Field);
    static readonly FillPattern Vineyard = Tile("vineyard", Field);
    static readonly FillPattern Construction = Tile("construction", Color.FromArgb(77, 196, 189, 25));
    static readonly FillPattern Landfill = Tile("landfill", Color.FromArgb(77, 214, 136, 26));
    static readonly FillPattern Quarry = Tile("quarry", Color.FromArgb(128, 140, 140, 140));
    static readonly FillPattern Cemetery = Tile("cemetery", Field);
    static readonly FillPattern Christian = Tile("cemetery_christian", Field);
    static readonly FillPattern Buddhist = Tile("cemetery_buddhist", Field);
    static readonly FillPattern Muslim = Tile("cemetery_muslim", Field);
    static readonly FillPattern Jewish = Tile("cemetery_jewish", Field);
    static readonly FillPattern Waves = Tile("waves", Water);
    static readonly FillPattern Standing = Tile("lines", Water);
    static readonly FillPattern Pond = Tile("pond", Water);
    static readonly FillPattern Wetland = Tile("wetland", Marsh);
    static readonly FillPattern Marshland = Tile("wetland_marsh", Marsh);
    static readonly FillPattern Swamp = Tile("wetland_swamp", Marsh);
    static readonly FillPattern Bog = Tile("wetland_bog", Marsh);
    static readonly FillPattern Reeds = Tile("wetland_reedbed", Marsh);

    internal static FillPattern? For(Feature f)
    {
        if (Osm.IsBuilding(f))
            return null;
        if (f.Get("amenity") == "grave_yard")
            return Cemetery;
        if (f.Get("amenity") == "fountain")
            return Standing;
        switch (f.Get("landuse"))
        {
            case "cemetery":
                return f.Get("religion") switch
                {
                    "christian" => Christian,
                    "buddhist" => Buddhist,
                    "muslim" => Muslim,
                    "jewish" => Jewish,
                    _ => Cemetery,
                };
            case "grave_yard":
                return Cemetery;
            case "construction" or "military":
                return Construction;
            case "farmland":
                return Farmland;
            case "farmyard":
                return Farmyard;
            case "flowerbed":
                return Flowers;
            case "forest":
                return Forest(f);
            case "grass":
                return Grass;
            case "landfill":
                return Landfill;
            case "meadow":
                return Meadow;
            case "orchard":
                return Orchard;
            case "quarry":
                return Quarry;
            case "vineyard":
                return Vineyard;
        }
        if (f.Get("leisure") == "horse_riding")
            return Farmyard;
        return f.Get("natural") switch
        {
            "beach" or "sand" => Beach,
            "grassland" => Grass,
            "scrub" => Scrub,
            "wood" => Forest(f),
            "water" => f.Get("water") switch
            {
                "pond" => Pond,
                "reservoir" => Standing,
                _ => Waves,
            },
            "wetland" => f.Get("wetland") switch
            {
                "marsh" => Marshland,
                "swamp" => Swamp,
                "bog" => Bog,
                "reedbed" => Reeds,
                _ => Wetland,
            },
            _ => f.Get("golf") switch
            {
                "green" => Meadow,
                "tee" or "fairway" => Grass,
                "rough" => Scrub,
                _ => f.Get("surface") switch
                {
                    "grass" => Grass,
                    "sand" => Beach,
                    _ => null,
                },
            },
        };
    }

    static FillPattern Forest(Feature f) =>
        f.Get("leaf_type") switch
        {
            "broadleaved" => Broadleaved,
            "needleleaved" => Needleleaved,
            "leafless" => Leafless,
            _ => Trees,
        };

    static FillPattern Tile(string name, Color tint)
    {
        using var stream = typeof(MapPatterns).Assembly.GetManifestResourceStream($"Patterns.{name}.png")
            ?? throw new InvalidOperationException($"Missing area pattern: {name}");
        using var image = SKBitmap.Decode(stream)
            ?? throw new InvalidOperationException($"Invalid area pattern: {name}");
        var pixels = image.Pixels;
        // Preserve the original alpha variation with stronger contrast on AtlasForge's dark map.
        return new FillPattern(
            image.Width,
            image.Height,
            (x, y) =>
            {
                var pixel = pixels[(int)y * image.Width + (int)x];
                return Color.FromArgb(
                    (byte)Math.Min(255, pixel.Alpha * 3),
                    pixel.Red,
                    pixel.Green,
                    pixel.Blue
                );
            },
            tint
        );
    }
}
