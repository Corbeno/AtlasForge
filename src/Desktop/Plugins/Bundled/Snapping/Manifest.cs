using AtlasForge;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin(
    "snapping",
    "Snapping",
    "1.0.0",
    Author = "AtlasForge",
    Description = "Snap drawn and dragged vertices to nearby nodes and way segments."
)]
[assembly: ProvidesCapability("atlas.snapping", "1.0.0")]
