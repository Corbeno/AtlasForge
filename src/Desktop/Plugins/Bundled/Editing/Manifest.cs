using AtlasForge;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin(
    "editing",
    "Drawing and selection",
    "1.0.0",
    Author = "AtlasForge",
    Description = "Select, draw, move and edit features. Provides selection commands for other tools."
)]
[assembly: OptionalCapability("atlas.snapping", ">=1.0.0 <2.0.0")]
[assembly: OptionalCapability("atlas.area-style", ">=1.0.0 <2.0.0")]
