using AtlasForge;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin(
    "changes",
    "Unsaved changes",
    "1.0.0",
    Author = "AtlasForge",
    Description = "Review and revert edits on the map."
)]
[assembly: OptionalPlugin("vector-map", ">=1.0.0")]
