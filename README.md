# AtlasForge 0.6.0

> [!WARNING]
> **AtlastForge is still in heavy development** Expect things to change, or break!
> Feel free to open an issue if you have any feedback. Good or bad!

AtlasForge is a desktop editor for OpenStreetMap data. It uses Avalonia and a custom OpenGL renderer.

AtlasForge is attempting to solve these problems:

- **Existing edtors are slow** and can't handle large scenes.
- Editors with the most features and plugin support (JOSM) have a **steep learning curve**.
- Different mapping workflows live in different applications, and are difficult to combine.

<p align="center">
  <img src="images/demo.png" alt="AtlasForge demo screenshot">
</p>

## Download

Right now AtlasForge isn't available as a download. Clone this repo and run `dotnet run` to get started.

This will change in the future!

## Mapping modes

AtlasForge seperates actions into mapping "modes". Right now there are only two: Standard and Building.

Plugins can add their own mode, which allows different views, editor tools, etc. More to come on this!

## Plugins

AtlasForge is built from the ground up with a plugin interface. Each feature in the app is already implemented as a plugin itself.

This means plugin developers have access to add to or edit any existing feature. Not happy with a core feature? Re-implement it!

## Credits

Map data © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright), available under the [Open Database License 1.0](https://opendatacommons.org/licenses/odbl/1-0/). See [third-party notices](THIRD-PARTY.txt) for runtime, font and library credits.
