using AtlasForge;

[assembly: OptionalPlugin("presets", ">=1.0.0")]
[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin(
    "validation",
    "OSM validation rules",
    "1.0.0",
    Author = "AtlasForge",
    Description = "Check tags, geometry, relations and road connectivity in the Validation panel."
)]
