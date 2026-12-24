using AtlasForge;

[assembly: ProvidesCapability("atlas.feature-loading", "1.0.0")]
[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin(
    "live",
    "Live map downloads",
    "1.0.0",
    Author = "AtlasForge",
    Description = "Download visible OpenStreetMap data and view feature history."
)]
