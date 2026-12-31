# AtlasForge contributor guide

AtlasForge is a .NET 10 desktop editor for OpenStreetMap nodes and ways on Windows and Linux. Avalonia hosts the UI and a custom OpenGL map. The world overview uses raster tiles. At zoom 15.5 the editor switches to editable vector geometry. Users can download live data, work on local OSM files, edit geometry and tags, and save or export changes.

Read [README.md](README.md) for app behavior, build instructions and diagnostics. Leave README.md edits to the project owner. Do not modify it. [PLUGINS.md](PLUGINS.md) is the consumer guide with working examples, public IDs, UI slots and lifecycle events.

## UI preferences

Prefer flat, compact panels. Use spacing, typography and alignment to group related items. Avoid nested cards, boxed list rows and redundant headings. Keep actions easy to find and show hover and keyboard focus clearly.

## Design features in plugins first

Apply this to every feature, bug fix and refactor, including small UI and rendering changes.

1. **Before coding**, identify the plugin that owns each behavior. Check [PLUGINS.md](PLUGINS.md) and the existing extension points. Ask whether an imported plugin could implement the same behavior using the public SDK and its declared dependencies.
2. **During implementation**, keep feature decisions, defaults, controls, state, drawing, interaction and cleanup in the owning plugins. Reuse existing contributions first. If the SDK lacks a capability, expose the smallest reusable operation that lets plugins supply the behavior. Avoid feature-specific host methods, renderer branches, constants or service contracts that merely forward one bundled feature.
3. **Before finishing**, review the diff against those boundaries. Move misplaced behavior into its owner in the same pass. Check that disabling the plugin removes its behavior and leaves unrelated features working. For new extension points, test a different use case and verify the bundled plugins against the [packaged SDK](PLUGINS.md#verify-bundled-plugins-against-the-packaged-sdk).

For example, VectorMap chooses which labels get markers, their sizes and spacing. Display draws them and supplies an `Overlay` hit test. Editing selects the returned feature. The shared renderer handles placement and collisions, and the host routes hit tests for any overlay. Neither needs to know why an apartment complex has a clickable marker.

## Where changes belong

- [src/Core](src/Core) owns the document model, geographic calculations, edits and OSM data handling.
- [src/Desktop/UI/Editor.cs](src/Desktop/UI/Editor.cs) hosts the window, document, selection, camera, map surface and event routing. Keep the settings shell and plugin management usable with every bundled plugin disabled.
- [src/Desktop/Plugins](src/Desktop/Plugins) contains the public API, registry, store and plugin settings. [Bundled](src/Desktop/Plugins/Bundled) contains the actual features.
- [src/Rendering](src/Rendering) provides the GL host, scene building, mesh primitives, raster math and the Avalonia overlay surface. VectorMap owns cartography. Live owns OSM requests and overview tiles. Navigation owns the scale bar and view persistence. Editing owns the tools and previews.

## Shared OSM logic

Put reusable OpenStreetMap logic in [src/Core/Osm](src/Core/Osm). This includes tag interpretation and validation, feature classification and naming, relation roles, and OSM data formats. **Check the [shared helpers](PLUGINS.md#shared-osm-helpers) first.** Plugins should reuse `Osm` and `TagText` whenever possible. If a rule is missing, add it there with unit tests so other plugins and headless commands can use it without an editor.

- Use `Osm.IsArea`, `Osm.IsBuilding` and `Osm.Describe` for standard OSM conventions. Use `doc.IsArea`, `doc.Geometry` and `doc.Title` when the active document’s rules should apply.
- Keep styling, interaction, editing workflows and network requests in their owning plugins. For example, `Osm.IsBuilding` recognizes buildings. VectorMap uses it to set their drawing and picking priority.
- Register overrides with `GeometryRule`, `FeatureTitle` or `AreaPriority`. Return null to defer. Use the indexed `Shape.IsArea` and `Shape.AreaPriority` in mesh workers so rendering and picking agree.

## Plugin conventions

AtlasForge is in early development and has no published plugins. Change APIs directly and update callers and documentation together. Skip compatibility shims, reserved IDs and tests that only assert removed features are absent.

1. Give each bundled plugin a folder under `src/Desktop/Plugins/Bundled/<Name>/`. Keep its entry class, helpers and shaders together. Create a project importing `../Plugin.props` and a Manifest.cs with a stable ID, version and dependencies. Add the assembly name to [BundledPlugins.cs](src/Desktop/Plugins/BundledPlugins.cs) and include its project in AtlasForge.slnx.
2. Implement `IAtlasPlugin.Configure(PluginBuilder)`. Register contributions here and use `EditorEvent.Starting` for work that needs the editor. Release subscriptions and owned resources on close. The registry publishes contributions only after configuration succeeds.
3. Resolve required dependencies first and prefer optional providers where possible. Use bundled order then imported filename order to break ties. Later registrations can replace earlier IDs. Input runs by descending priority and then reverse plugin order. Use LoadBefore and LoadAfter for explicit configuration ordering. Prefix new IDs to avoid accidental overrides. Publish shared contracts through `Service<T>()` and use `GetService<T>()` for optional collaborators. Handle missing plugins. Build each DLL against `AtlasForge.PluginApi` and its declared provider projects. Keep implementation types in their owning plugin. Keep editor-wide service interfaces such as [ISnappingService](src/Desktop/Plugins/ISnappingService.cs) in the public plugin API. Declare capability providers and consumers in manifests. Use IPluginLifecycle for asynchronous setup and reverse-order cleanup. Headless commands register with CliCommand and must work without an editor.
4. Keep public API and Editor XML comments simple. Explain what each field or parameter does and when to use it. Update PLUGINS.md alongside API changes.

Use `PluginBuilder.Tool` and `IPendingOperation` for tools, `Overlay` for logical-pixel drawing and `MapStyle` for worker-side cartography. Verify SDK-only builds with [the public plugin test](PLUGINS.md#verify-bundled-plugins-against-the-packaged-sdk). Files and Live handle data sources. Navigation and Editing handle map interactions. Tags and Presets cooperate on the inspector. Each plugin owns its default keys. Pass a Shortcut to Command or CommandAsync, or call RegisterShortcut for a control that handles its own key events. Shortcuts manages the Keybinds page and saved overrides. Display controls label and node visibility independently of VectorMap, so disabling display controls should leave roads visible. Imagery owns the satellite layer and alignment UI.

## Settings, imports and trust

- Save plugin changes for the next launch. Offer **Restart now** or **Later** once on **Done** when settings have changed. Avoid prompts on individual edits or after reverting changes. Later keeps the current session intact.
- Support local DLL and .afplugin uploads and HTTPS Git repository imports. Git imports read one compiled DLL or .afplugin package at the default branch root. Keep imports explicit, with no plugin browser or automatic repository builds.
- Imported plugins start disabled. Approval is tied to the hash of the entire DLL or archive. Changed code needs fresh approval. Plugins run in process with the user's permissions and can stall the GPU. Only run trusted code. `--safe-mode` skips imported plugins for recovery.
- Preferences, plugin state and installed DLLs live under the app's local data directory. Use `ATLASFORGE_DATA` to isolate manual testing from personal settings.

## GPU rendering

[PluginApi.cs](src/Desktop/Plugins/PluginApi.cs) exposes `Shader`, `RenderPass` and `RemoveRenderPass`. [PluginRegistry.cs](src/Desktop/Plugins/PluginRegistry.cs) collects enabled contributions. [MapRenderer.cs](src/Rendering/OpenGL/MapRenderer.cs) manages the context, program linking, frame target, pass execution and teardown.

| Pass and shader ID | Order | Owner |
| --- | ---: | --- |
| `imagery` | 100 | Imagery draws satellite textures |
| `fill` | 200 | VectorMap draws polygon interiors |
| `line` | 300 | VectorMap draws strokes and nodes |

Use order 250 to draw between polygons and roads. Shader and pass IDs are independent. Reuse a shader ID to change appearance while preserving the pass's attributes and uniforms. Replace a pass to change drawing logic. Avalonia controls and overview tiles can cover GL output.

- Place bundled stage pairs in the plugin's `Shaders/` folder. Each plugin embeds its own resources. Use distinct shader IDs to avoid unintended overrides. Call `plugin.EmbeddedShader(GetType().Assembly, id)` from the plugin folder so Debug can find the files. The host adds the desktop GL 3.3 or GLES 3.0 header from `src/Rendering/Shaders/`. Omit `#version` in stages.
- Create a fresh `IRenderPass` per context. Allocate buffers and textures in `Draw`, delete them in `Release`, and drop references without GL calls in `ContextLost`. The host owns the GL API, programs and each pass's vertex array. Configure all attributes your pass uses and restore extra GL state you change.
- Look up program handles and uniform locations each frame. Debug reload swaps programs together and preserves the last working set on errors. At startup a broken override can fall back to an earlier definition. Missing programs skip dependent passes.
- `RenderFrame` dimensions are physical pixels. Camera coordinates use logical pixels. CPU mesh callbacks can run concurrently on worker threads. Keep UI access out of them.

## Code health review for large changes

Before finishing a large change, review the entire feature diff, including new files and work from earlier iterations. Do this automatically for changes that span subsystems, introduce public APIs or substantially alter a complex code path.

- Trace the behavior end to end. Consolidate duplicated rules and calculations, remove obsolete paths and state, and check plugin ownership.
- Simplify branching and data flow. Use clear names and focused functions. Keep abstractions only when they make the code easier to follow or maintain.
- Check hot paths for repeated work and unnecessary allocations. Review cache invalidation, thread ownership and resource cleanup where relevant.
- Check edge cases and add focused regression tests for gaps. Fix issues found in the changed code during the same pass. Keep unrelated cleanup out of the diff.

Re-read the resulting diff and run the relevant verification below after cleanup. Briefly report what changed, what was verified and any remaining risks.

## Verification

Run from the repository root with the .NET 10 SDK. Restore local tools with `dotnet tool restore` if needed.

```sh
dotnet csharpier check .
dotnet test AtlasForge.slnx -c Release -m:1 -warnaserror
dotnet build AtlasForge.csproj -c Debug -m:1 -warnaserror
```

Use one variable per declaration. Keep formatting changes scoped to touched files. If a running editor locks the Debug output, build with a separate `-p:BaseOutputPath=bin/verify-plugins/`.

Unit tests run without a desktop. Rendering and UI changes also warrant offscreen smoke checks on a desktop with a GPU. Build the diagnostic runner with `dotnet build tests/AtlasForge.Diagnostics -c Debug -m:1 -warnaserror` and repeat with `-c Release`. Run the built DLLs from a writable scratch directory such as `bin/verify-ui` because diagnostics append to `results.txt` and overwrite screenshots. With default build paths, run these commands from that directory.

```sh
dotnet ../diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll --smoke --presets --detail
dotnet ../diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll --smoke --presets --detail --imports
dotnet ../diagnostics/Debug/net10.0/AtlasForge.Diagnostics.dll --smoke --shaders
```

Check the latest log entries. The Release check exercises individual plugins, the all-disabled shell, restart behavior and editor interactions. The Debug check reads back pixels from a custom plugin shader and deliberately triggers compile failures. Look for successful fallback and recovery after those errors. The GPU path was exercised on Windows through ANGLE/GLES. Verify desktop GL separately when changing profile-specific behavior.
