# AtlasForge contributor guide

AtlasForge is a .NET 10 desktop editor for OpenStreetMap nodes and ways on Windows and Linux. Avalonia hosts the UI and a custom OpenGL map. The world overview uses raster tiles. At zoom 15.5 the editor switches to editable vector geometry. Users can download live data, work on local OSM files, edit geometry and tags, and save or export changes.

Read [README.md](README.md) for app behavior, build instructions and diagnostics. [PLUGINS.md](PLUGINS.md) is the consumer guide with working examples, public IDs, UI slots and lifecycle events.

## Where changes belong

- [src/Core](src/Core) owns the document model, geographic calculations, edits and OSM data handling.
- [src/Desktop/UI/Editor.cs](src/Desktop/UI/Editor.cs) hosts the window, document, selection, camera, map surface and event routing. Keep the settings shell and plugin management usable with every bundled plugin disabled.
- [src/Desktop/Plugins](src/Desktop/Plugins) contains the public API, registry, store and plugin settings. [Bundled](src/Desktop/Plugins/Bundled) contains the actual features.
- [src/Rendering](src/Rendering) provides the GL host, scene building, default CPU mesh and style logic, tile infrastructure and Avalonia overlays. Some drawing still happens above the GL surface.

**Build features as plugins.** A plugin should own its controls, behavior, state, rendering and cleanup. For example, imagery controls belong in ImageryPlugin. Avoid adding feature-specific methods to Editor that a plugin merely calls. When an extension point is missing, expose a reusable primitive that an imported plugin could also use.

## Plugin conventions

AtlasForge is in early development and has no published plugins. Change APIs directly and update callers and documentation together. Skip compatibility shims, reserved IDs and tests that only assert removed features are absent.

1. Give each bundled plugin a folder under `src/Desktop/Plugins/Bundled/<Name>/`. Keep its entry class, helpers and shaders together. Register its factory and stable ID in [BundledPlugins.cs](src/Desktop/Plugins/BundledPlugins.cs).
2. Implement `IAtlasPlugin.Configure(PluginBuilder)`. Register contributions here and use `EditorEvent.Starting` for work that needs the editor. Release subscriptions and owned resources on close. The registry publishes contributions only after configuration succeeds.
3. Bundled plugins load in registration order, followed by imports in filename order. Later registrations can replace earlier IDs. Input handlers run in reverse order. Prefix new IDs to avoid accidental overrides. Use `FindPlugin<T>()` for optional collaborators and handle missing plugins.
4. Keep public API and Editor XML comments simple. Explain what each field or parameter does and when to use it. Update PLUGINS.md alongside API changes.

Files and Live handle data sources. Navigation and Editing handle map interactions. Tags and Presets cooperate on the inspector. Shortcuts manages keybindings. Display controls label and node visibility independently of VectorMap, so disabling display controls should leave roads visible. Imagery owns the satellite layer and alignment UI.

## Settings, imports and trust

- Save plugin changes for the next launch. Offer **Restart now** or **Later** once on **Done** when settings have changed. Avoid prompts on individual edits or after reverting changes. Later keeps the current session intact.
- Support local DLL uploads and HTTPS Git repository imports. Git imports read a single compiled DLL at the default branch root. Keep imports explicit, with no plugin browser or automatic repository builds.
- Imported plugins start disabled. Approval is tied to the DLL hash. Changed code needs fresh approval. Plugins run in process with the user's permissions and can stall the GPU. Only run trusted code. `--safe-mode` skips imported plugins for recovery.
- Preferences, plugin state and installed DLLs live under the app's local data directory. Use `ATLASFORGE_DATA` to isolate manual testing from personal settings.

## GPU rendering

[PluginApi.cs](src/Desktop/Plugins/PluginApi.cs) exposes `Shader`, `RenderPass` and `RemoveRenderPass`. [PluginRegistry.cs](src/Desktop/Plugins/PluginRegistry.cs) collects enabled contributions. [MapRenderer.cs](src/Rendering/OpenGL/MapRenderer.cs) manages the context, program linking, frame target, pass execution and teardown.

| Pass and shader ID | Order | Owner |
| --- | ---: | --- |
| `imagery` | 100 | Imagery draws satellite textures |
| `fill` | 200 | VectorMap draws polygon interiors |
| `line` | 300 | VectorMap draws strokes and nodes |

Use order 250 to draw between polygons and roads. Shader and pass IDs are independent. Reuse a shader ID to change appearance while preserving the pass's attributes and uniforms. Replace a pass to change drawing logic. Avalonia controls and overview tiles can cover GL output.

- Place bundled stage pairs in the plugin's `Shaders/` folder. Use unique filenames across bundled plugins because embedded resources share a namespace. Call `BundledPlugins.RegisterShader` from the plugin folder so Debug can find the files. The host adds the desktop GL 3.3 or GLES 3.0 header from `src/Rendering/Shaders/`. Omit `#version` in stages.
- Create a fresh `IRenderPass` per context. Allocate buffers and textures in `Draw`, delete them in `Release`, and drop references without GL calls in `ContextLost`. The host owns the GL API, programs and each pass's vertex array. Configure all attributes your pass uses and restore extra GL state you change.
- Look up program handles and uniform locations each frame. Debug reload swaps programs together and preserves the last working set on errors. At startup a broken override can fall back to an earlier definition. Missing programs skip dependent passes.
- `RenderFrame` dimensions are physical pixels. Camera coordinates use logical pixels. CPU mesh callbacks can run concurrently on worker threads. Keep UI access out of them.

## Verification

Run from the repository root with the .NET 10 SDK. Restore local tools with `dotnet tool restore` if needed.

```sh
dotnet csharpier check .
dotnet test AtlasForge.slnx -c Release -m:1 -warnaserror
dotnet build AtlasForge.csproj -c Debug -m:1 -warnaserror
```

Use one variable per declaration. Keep formatting changes scoped to touched files. If a running editor locks the Debug output, build with a separate `-p:BaseOutputPath=bin/verify-plugins/`.

Unit tests run without a desktop. Rendering and UI changes also warrant offscreen smoke checks on a desktop with a GPU. Run the built DLLs from a writable scratch directory such as `bin/verify-ui` because diagnostics append to `results.txt` and overwrite screenshots. With default build paths, run these commands from that directory.

```sh
dotnet ../Release/net10.0/AtlasForge.dll --smoke --presets --detail
dotnet ../Debug/net10.0/AtlasForge.dll --smoke --shaders
```

Check the latest log entries. The Release check exercises individual plugins, the all-disabled shell, restart behavior and editor interactions. The Debug check reads back pixels from a custom plugin shader and deliberately triggers compile failures. Look for successful fallback and recovery after those errors. The GPU path was exercised on Windows through ANGLE/GLES. Verify desktop GL separately when changing profile-specific behavior.
