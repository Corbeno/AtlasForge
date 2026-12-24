using AtlasForge;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin(
    "editing",
    "Geometry editor",
    "1.0.0",
    Author = "AtlasForge",
    Description = "Select, draw and reshape features."
)]
[assembly: OptionalCapability("atlas.feature-loading", ">=1.0.0 <2.0.0")]
[assembly: ProvidesCapability("atlas.snapping", "1.0.0")]
