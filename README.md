# AtlasForge 0.6.0

AtlasForge is a desktop editor for OpenStreetMap nodes, ways and relations. It uses Avalonia and a custom OpenGL renderer. Both x86-64 packages include the .NET runtime.

## Start editing

- **Windows** — Run `AtlasForge.exe`. The build is unsigned. Use a GPU driver with Direct3D 11 support for ANGLE, or desktop OpenGL 3.3.
- **Linux** — Extract `tar -xzf AtlasForge-linux-x64.tar.gz`, then run `./AtlasForge`. Use a glibc distribution with an X11 or XWayland desktop, fontconfig, libX11, libICE, libSM, libXext and a working GLX 3.3+ or EGL / GLES 3 driver. This build was cross-published from Windows. A Linux desktop was unavailable for testing.

The first launch shows the world. Scroll to zoom, or Shift + double-click a place to edit there. When **Live data** is on, visible editing areas are sent as bounding boxes to the [OpenStreetMap editing API](https://wiki.openstreetmap.org/wiki/API_v0.6) at zoom 15.5 through 23. Click **Live data** to pause editable data downloads. Overview tiles and satellite imagery continue to load.

Use **File** to open a local map, save a copy or export changes. Use **View** for imagery and **Settings → Display** for labels and nodes. Set snapping under **Settings → Editing** and manage preset data under **Settings → Presets**. AtlasForge remembers **Labels**, **Nodes** and **Snap to nodes and ways** between sessions. Labels and snapping default to on. **Nodes** defaults to **Adaptive**.

**Arrange panels** by dragging a tab. The panel stays docked while you reorder tabs. Drag away from the tab bar to pull it into a floating window in the same motion. Drop it over the center of the map or outside the editor to keep it floating. Drop on a highlighted edge to dock it. Inspector and Changes start on the right and Validation starts on the left.

**Group panels as tabs** by dragging onto a tab header. Aim at the left half of a tab to insert before it or the right half to insert after it. Tabs slide aside to show the drop position when you join a group or reorder tabs within it. To stack panels on the left or right, drop in the upper or lower half of the panel body for **Stack above** or **Stack below**. To insert between two panels, drop on their divider. Drag the divider to change their heights. Hiding a group gives its space to the others. Reopening it restores the split. The bottom edge uses a single tab group.

Drag a floating panel by its header. Drop a tab on another floating window to group them. Drop on the header to choose its position or on the panel body to add it at the end. Drag the four-arrow grip on the left to move the whole group. Drag a tab away to split it out or dock it in the editor. Hold **Ctrl** while dropping to keep it floating even over a docking zone. **Esc** cancels the drag. Right-click a tab and choose **Pop out** to float it without dragging. Right-click a tab or floating header to choose a dock. Drag a divider to resize a group or an edge or corner to resize a window.

AtlasForge reopens docked and floating groups at startup with the saved tab order, active tab in each group, split sizes and floating window positions and sizes. The Inspector appears when there is a selection or a tool to inspect. Choose **View → Reset panel layout** to restore the defaults.

Open **Settings → Keybinds** to customize shortcuts. Click a shortcut, press the new combination and click **Save**. You can change each alternate separately. If another action in the same context uses the combination, choose a different one or reassign the other action first. Use the reset arrow beside an action or **Reset all** to restore defaults.

AtlasForge saves display, imagery and snapping preferences in `AtlasForge/preferences.json` and customized shortcuts in `AtlasForge/keybinds.json` under local application data (or under `ATLASFORGE_DATA` if set). Mouse gestures are listed for reference. Each plugin [registers its own keyboard defaults](PLUGINS.md#register-a-keyboard-shortcut). Disabled plugins keep their saved keys and are excluded from **Reset all**.

AtlasForge remembers the center and zoom of the last place you viewed, including places in tile mode. It saves after navigation settles and when the window closes. Returning to the full world or opening a local file leaves your place intact. Start with `--world` to bypass restoration. To reset the location, close AtlasForge and delete `AtlasForge/view.json` under local application data (or under `ATLASFORGE_DATA` if set). This file stores only latitude, longitude and zoom. Save your edits separately.

Choose **Open in** in the header to view the current area on OpenStreetMap or edit it in Rapid or iD in your default browser. The link includes the map center and zoom. Local files and unsaved edits stay in AtlasForge.

Select a node, way or area to see the last editor and date for the loaded version at the bottom of the inspector. Click **Last edited by** to view public versions, newest first. Choose **Open in OSM** to open the object's OpenStreetMap page in your browser. Both actions send the object type and ID even for local files or when live downloads are paused. New local objects have no published history or page. Live map downloads supplies history and Navigation supplies the browser link.

## Mapping modes

Start in **Standard** on every launch. Open the header mode menu to choose a task. Longer lists include search. Click a heart to pin a one-click button beside the menu. Switching modes cancels an unfinished line, area or rectangle. Completed edits stay in the document. The menu appears when at least one enabled plugin provides a mode.

**Buildings** opens the rectangle tool. Click the two ends of a wall, move to either side and click the opposite wall. A dot previews where the first click will land. Within 9 screen pixels, the closest building corner takes priority, followed by the nearest point on a building edge. Snapping copies the position without changing the existing building. The second click checks for a building corner within 9 pixels of the pointer first, then of the parallel-aligned endpoint. A ring around the endpoint confirms a corner snap. Away from corners, move within 9 screen pixels of a building edge and within 7° of its direction to snap parallel. A dot marks the snapped endpoint. Your first corner stays fixed and no nodes are shared. Hold **Alt** on either click to bypass snapping. Keep clicking to draw the next building. For two-click drawing, press **0**, select a building, press **5** and click opposite corners. Its longest wall sets the angle. New buildings stay unselected. Escape cancels a draft, then returns to selection while keeping Buildings active.

The Buildings toolbar keeps **Select** (**0**), **Point** (**1**), **Way** (**2**) and **Area** (**3**) alongside **Squared Area** (**4**) and **Rectangle** (**5**). Use the dropdown beside **Rectangle** to pick a common building type or search **All types**. Choose **Edit tags** to enter one `key=value` per line. Enter an optional preset name before applying to save the tags for quick reuse. The last tags, saved configurations and both checkboxes persist across launches. The initial type is `building=yes`. **Squared Area** (**4**) draws a building one vertex at a time and applies the same tags as Rectangle. With **Auto square** on, the last wall snaps to the square closing corner from either side. Press **Enter** to finish and keep drawing with **Squared Area**. Toggle **Auto square** in the toolbar or press **Shift+Q** to constrain subsequent segments to parallel or perpendicular angles. **Area** (**3**) keeps its normal freehand geometry, `area=yes` tag and selection behavior. Customize the Buildings shortcuts under **Settings → Keybinds** while the mode is active.

**Auto merge** starts on in the Buildings toolbar. The preview shows the combined outline. Rectangles drawn in this document session merge when their tags match and they overlap or share all or part of a wall. A single shared corner leaves them separate. Existing data, freehand areas, relation members and shared or tagged vertices are excluded. Undo restores the previous footprints in one step. If the result would require a courtyard or another ring, adjust the wall or turn merging off.

## Plugins

Keep the **Bundled** directory beside the executable when copying or distributing AtlasForge. It contains fourteen independent plugin DLLs, including the vector renderer, preset archives and shaders. Only the recognized files in this directory are treated as bundled.

Open **Settings → Plugins** to toggle bundled or imported features. Restart AtlasForge to apply the changes. The base window, map surface, document and plugin settings remain available with all fourteen bundled plugins off. Core classifies closed ways and supplies display names even when plugins are disabled. Plugins can [override these defaults and area priority](PLUGINS.md#customize-names-and-areas). Geometry editing provides selection for the tag inspector and presets. Leave OSM files enabled to save edits.

Each entry shows its ID, author, version, dependencies and failures. Enable a plugin to review the other plugins it requires. Approve each imported DLL or package in the group individually. Disabling a provider lets you disable its required dependents together. Optional features stay usable without their providers. Missing dependencies require manual installation. Click **Done** and choose **Restart now** or **Later**.

Choose **Choose plugin** to import a local plugin, or paste an HTTPS Git repository URL and click **Import Git repo**. Git must be on your PATH for repository imports. The default branch must have one compiled plugin DLL or .afplugin archive at its root. AtlasForge reads that file without checking out or building the project. There is no catalog or automatic update check.

**Only enable code you trust.** Imported plugins start disabled. Enabled plugins run in the desktop process with your account's permissions. Start with `--safe-mode` to skip imported plugins and turn off a faulty plugin. AtlasForge saves toggles in `plugins.json` and assemblies in `plugins/` alongside `preferences.json`. To remove a plugin, close the app and delete its DLL or package. Any changed archive or DLL needs approval again.

The provider selector lets you choose which plugin supplies a capability such as snapping. Automatic uses the first compatible enabled provider. Enable a pinned provider separately. Changes take effect at restart. Packages can contain private libraries, native code and assets. Approval covers the entire archive.

SDK 2.0.0 adds movable plugin tabs, temporary controls and commands, and selectable map providers. Right-click a tab title to move it. Use **View** to change layer opacity or switch providers. Unfinished tools can block a switch or zoom to overview. Finish or cancel the operation first. If a callback fails three times, review **Settings → Plugins → Retry callbacks**.

Start with the [SDK quick start](src/PluginSdk.md) to add an inspector control. See [Writing plugins](PLUGINS.md) for examples of custom tools, immutable features, undoable transactions, detailed change events, shared services and cancellable background analysis. Each bundled plugin can also be [built as an independent DLL](PLUGINS.md#build-a-bundled-plugin-separately). Older plugins need a [manifest](PLUGINS.md#declare-dependencies) and a rebuild against `AtlasForge.PluginApi.dll`.

## Satellite imagery

Open **View** in the header and select **Satellite** to show Esri World Imagery from zoom 15.5. Choose **Map only** to turn it off. The renderer places aerial and satellite photos beneath the OSM geometry and reduces polygon opacity. If the map is crowded, open **Settings → Display** to hide **Labels** or change the **Nodes** mode. Below zoom 15.5 the world overview shows OSM tiles, even with Satellite selected and Live data paused.

**Ctrl + left drag** shifts only the imagery. Use the alignment arrows in **View** for 0.25 m steps. Positive E moves east and positive N moves north. **Reset** restores zero offset. Check against reliable local control points or GPS traces before tracing. Photos can be old or displaced, and tall buildings can lean. Recheck the alignment when moving to another area. Offsets stay in memory for the current document and never change OSM coordinates or exports.

[Esri World Imagery](https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer) is publicly accessible without a key. [Esri permits tracing for OSM](https://wiki.openstreetmap.org/wiki/Esri_World_Imagery). The imagery remains copyrighted. Source imagery credits include Esri, Vantor, Earthstar Geographics and the GIS User Community.

AtlasForge starts with **Map only** by default and remembers your last imagery choice across restarts. When enabled, visible tile coordinates go to Esri. AtlasForge requests up to six imagery tiles at a time. Alongside visible imagery, it keeps up to 192 offscreen tiles in memory for the current session, favoring nearby areas and similar zoom levels. Panning back reuses those tiles without downloading them again. Imagery tiles are never saved to disk. Satellite follows the visible map even when Live data is paused, an OSM request fails, or you open a local file. Choose **Map only** before opening a sensitive file to avoid sending its visible tile coordinates to Esri.

## Feature presets

When you place a point or finish a way or area, the **Feature type** dropdown opens in the right inspector. Type to search, or press **Esc** to skip choosing a preset. To reopen it, select the feature and press **P** or click **Feature type**. The dropdown shows recently applied presets and brands first, most recent at the top. This order is saved in `preferences.json` across restarts. Click a result or press **Enter** to apply it immediately. Points, vertices on ways, lines and areas have separate results. Search by English name, synonym, preset ID or OSM tags such as `highway=residential`. Use the category selector to narrow the results.

Try creating a point with **N**, then searching for `coffee`. Click the arrow beside **Cafe** to review it, fill in a name and use the dropdown next to **Cuisines** to select a value. For fields that accept multiple values, selecting an option again removes it. **Add field** offers additional keys such as wheelchair access. The inspector also shows fields for the current preset. Hover over the info icon beside the feature type for the ID, version, coordinates or measurements.

**Fields** and **Tags** edit the same draft. Paste one `key=value` per line, or use the copy button to copy every tag. Additional equals signs in values are preserved. Embedded line breaks are written as `\n` and literal backslashes as `\\`. Clear a field or remove a line to delete a tag. Valid edits apply after a half-second pause or immediately when you leave the input. Invalid lines and duplicate keys stay in the editor for correction. Escape discards pending edits. Use Undo for changes that have already applied.

Review **Tag changes**, including removals when switching types. The picker uses the schema's identifying tags, additional tags, removal rules and geometry-specific defaults. **Apply preset** or **Ctrl+Enter** commits the form as one undoable change. Choose **Back** to return to the list. Escape or clicking outside dismisses the dropdown without applying the draft. Raw tag edits made before opening the picker are applied separately.

The bundled English catalog comes from [OpenStreetMap's iD Tagging Schema](https://github.com/openstreetmap/id-tagging-schema), release 7.4.0. It contains 1,738 definitions after excluding internal templates, plus 766 field definitions. Of these presets, 1,561 are searchable for editable geometries. The rest are relation-only or marked non-searchable by the schema. Existing objects may still match hidden definitions.

### Brand presets

Press **P** on a selected feature and type a brand such as `McDonald's`, `Starbucks` or `KFC`. Choose **Brands** from the category menu to browse just the brands for that geometry. The offline [Name Suggestion Index](https://github.com/osmlab/name-suggestion-index) release 9.0.20261121 supplies 19,421 entries in the brands tree, including regional variants. This count includes multiple feature types for the same brand. For example, a store and its sign are separate presets.

Search accepts alternate names, localized names and Wikidata identifiers. Check the feature type and region, then review the proposed classification, name, brand, Wikidata ID and any other suggested tags. The fields come from the corresponding iD type or its general category. Different branches may have different services or opening hours. Check these on the ground. Edit fields as needed or use the raw tag editor after applying.

AtlasForge uses the feature's `addr:country` code when available to rank variants. It does not infer a country from coordinates or restrict results to that country. Region labels show the index's country and subdivision codes, custom region identifiers or coordinate arrays. Existing brands are recognized by classification plus `brand:wikidata` or `brand`. A name alone does not assign a brand. Changing presets removes matching suggested tags from the previous selection and shows the changes before committing.

The picker uses a native form renderer. Translated interfaces, relation presets and specialized iD widgets such as a schedule builder are outside this release. Complex values can be entered in OSM syntax.

### Updating without rebuilding

In **Settings → Presets**, choose **Check for updates**. AtlasForge checks the iD tagging schema and Name Suggestion Index independently on the official npm registry only on request. If a newer compatible release is available, select **Install**. The new data becomes available immediately and is saved for this user. The check sends no map or search data. **Use bundled** in the same dialog removes a downloaded override.

The updater verifies the SHA-512 digest published by npm and validates the catalog before replacing the previous file. It extracts only selected data files and the license. No npm install or package scripts are involved. New major versions require a compatibility review. A missing or unreadable override falls back to the embedded bundle. Overrides live in `AtlasForge/iD-presets.zip` and `AtlasForge/iD-brands.zip` under the local application data folder, or under the base folder selected by `ATLASFORGE_DATA`.

### Refreshing the copy shipped to everyone

From the source directory, run these commands with the .NET 10 SDK. Enable Presets in Settings first. The first two commands update the source bundles from the official releases. To reproduce the originals, append `7.4.0` to the first command and `9.0.20261121` to the second. Rebuild after updating so the new file is embedded.

```sh
dotnet run -c Release -- --plugin presets bundle-presets
dotnet run -c Release -- --plugin presets bundle-brands
dotnet run -c Release -- --test
dotnet run -c Release -- --smoke --presets --detail
```

Commit the refreshed `assets/iD-presets.zip` and `assets/iD-brands.zip` with updated release numbers and notices. Use the publish commands below for distribution. The optional `--test-updater` diagnostic checks the live registry, verifies a download in a temporary folder, and tests bad checksums and fallback without modifying the installed catalog.

## Edit several features

Hover over a point or vertex to see a soft yellow glow. A dashed yellow ring marks selected points and stays visible while you hover.

Hover over a way to see a soft yellow glow along both sides of a line. On areas, the highlight follows the width of the shaded ribbon as you zoom, with a faint glow outside the boundary. Select a way to see a dashed yellow outline and direction arrows on longer segments. Hovering over a selected way shows both cues. The original stroke stays visible, including the dashes on sidewalks and cycleways.

The status bar shows how many features are selected and updates as **Keep searching** adds matches. When two or more features are selected, the right panel switches to **Edit features**. Expand the node, way and relation counts to inspect one feature or remove it from the selection.

Shared tags show their values. **Multiple values** means values differ or some features lack the tag. A count beside the key shows how many have it. Type a replacement or open the arrow for up to twelve common values and their counts. Use **×** to mark a tag for removal from the group. Enter new tags under **Add tags**, one key=value per line.

Choose **Apply to N** to commit all changes in one undo step. Unedited tags retain their individual values. **Discard** cancels the draft. While edits are pending, new search matches wait so the group stays fixed. To use presets or see history, select a single feature.

## Search loaded data

Press **Ctrl+F** on the map or choose **View → Search local data**. Enter `building=yes` and press **Enter** to select every matching object. This searches the entire loaded document, including offscreen objects, local files and unsaved edits. The query stays on your computer. In editing view, **Z** zooms to the selection with Geometry editing enabled.

Choose **Replace selection**, **Add to selection**, **Remove from selection** or **Keep only matches**. The last option narrows the current selection and can clear it. Closing the dialog, including with **Esc**, saves the current text, selection mode, case sensitivity and regex setting in `preferences.json`. After a restart, **Ctrl+F** restores them without running the search.

Click the arrow inside the search box or press **↓** to choose from the last 20 distinct completed queries, newest first. Each restores the options you last used with it. Edit the query or press **Enter** to run it. Searches with no matches are included. Drafts and invalid queries stay out of the list. **Clear search history** empties both the list and the search box.

Check **Keep searching** with **Replace selection** or **Add to selection** to highlight new matches as data loads. Your choice applies to the initial search. Later downloads add matching nodes, ways and relations, even if the first search found nothing. Changing or clearing the selection stops the search immediately. To stop and keep the current highlights, click **Stop searching** in the status bar. This option starts off, does not start downloads and resets when you open another document or restart AtlasForge.

| Query | Matches |
| --- | --- |
| `building=* -name=*` | Objects with a building tag and no name tag |
| `type:way (building=yes OR building=house)` | Ways with either building value |
| `"addr:street"="Baker Street"` | An exact street value |
| `name:park` | Names containing “park” |
| `name~"^(Main\|Park)"` | Names starting with Main or Park |
| `building:levels>=3` | Numeric tag values of at least three |
| `closed nodes:5-10` | Closed ways with 5 to 10 node references, including the repeated endpoint |
| `type:relation members:2- role:outer` | Relations with at least two members and an outer role |
| `selected modified` | Selected objects queued for creation or modification |

Spaces, `AND` and `&` require both terms. Use `OR` or `|` for alternatives and `-` or `NOT` to exclude. Group terms with parentheses. A bare word searches within keys and values. Use `=` for a whole value, `!=` to exclude it, `*` as a wildcard for an entire key or value, and `name:-` for a missing name. Quote text with spaces or query operators.

Matching ignores case unless **Case sensitive** is checked. Use `~` or `!~` for a .NET regular expression on a value. **Regular expressions** also treats tag keys and text values as patterns. Use `^` and `$` to anchor matches. Invalid expressions and regex timeouts leave the selection unchanged.

Other filters include `type:node`, `tagged`, `untagged`, `new`, `area` (standard OSM classification), `user:"Jane Doe"`, `id:42`, `version:2`, `changeset:123` and `tags:1-3`. Numeric filters accept a single number, an inclusive range or a minimum such as `tags:2-`.

## Search OpenStreetMap

Click **Search** or press **Ctrl+Shift+F**. Type at least two characters of a place, address, street or landmark. Results appear automatically after a 450 ms pause. Click a result or use **↑/↓** and **Enter**. **Esc** closes the window. Reopen Search to return to one of your last six places this session.

For exact names, countries rank first, followed by states, then cities and towns. Equally ranked matches closest to the map center come first. The full-world view leaves ties in the provider’s order. Search for `Kansas` to see the state or `Kansas City, Missouri` to narrow the search. Shift + double-click on the overview to start editing.

Search sends typed queries to [Photon](https://github.com/komoot/photon) even with Live data paused. When zoomed in, requests include the map center rounded to two decimal places and the zoom level. Avoid confidential information. AtlasForge caches results in memory and spaces requests at least one second apart. The public demo server is for occasional searches only. For frequent use or wider deployments, set `ATLASFORGE_PHOTON` to your own HTTPS Photon `/api/` endpoint. The previous Nominatim setting `ATLASFORGE_SEARCH` no longer applies.

## World map

Press **G** or use the globe beside the zoom controls to see the world. Scroll over the area you want or double-click to zoom two levels. **Shift + double-click** jumps directly into editing at that location. Start the app with `--world` to begin in the overview.

Below zoom 15.5 the live workspace switches to standard OpenStreetMap tiles. Editing gestures are suspended, and existing changes and unfinished drawings are retained. The selection count stays visible and **Keep searching** remains active if enabled. At 15.5 and above the editable vector renderer, selection highlights and inspector return. The Labels switch controls the editor's own text. Names printed on raster tiles are part of the image.

The overview requests only visible tiles from [OpenStreetMap](https://operations.osmfoundation.org/policies/tiles/). It keeps decoded images in memory and caches PNGs with HTTP expiry and validators in the per-user local application data directory under `AtlasForge/Maps`. To use another compatible PNG tile provider, set `ATLASFORGE_TILES` to an HTTPS template containing `{z}`, `{x}` and `{y}`. Set `ATLASFORGE_CACHE` to override the cache base directory.

Opening a local file centers its contents, pauses editable data downloads and keeps its vectors visible at lower zooms. Press **G** to browse the online overview. If live downloads fail, click **View details** on the map notification to see the cause and any retry time. Overview tiles retry automatically with increasing delays. Editable data stays paused until you click **Paused**. You can also hover over **Paused** to review the error. Use local extracts for large offline jobs and follow the [API usage policy](https://operations.osmfoundation.org/policies/api/).

## Map appearance and loading

Roads use the [iD editor's highway colors and casings](https://github.com/openstreetmap/iD/blob/develop/css/30_highways.css). Primary roads are orange, secondary roads yellow and residential roads white. Dashed strokes distinguish paths, cycleways and railways. The GPU carries the dash phase through consecutive segments. With **Nodes → Always visible**, standalone points and junctions stay visible at editing zooms. **Adaptive** shrinks and fades these dots and softens their outlines as you zoom out. Nearby dots share space, with larger junctions drawn first. Full detail returns at zoom 19. **On hover** shows handles on hovered and selected features. **Hidden** keeps selection and active editing handles only. All modes preserve picking and snapping. Labels have their own switch. An older unchecked Nodes setting opens as Hidden. Nodes shared only by neighboring areas appear on hover. A junction stays visible if a line shares the node or a way revisits it. Closing a ring and crossing without a common node do not create junctions. Hover over a way or area in Select mode to see its other vertices. This is a native adaptation of common iD styles, with the AtlasForge dark background and selection color.

Street names sit at fixed points along their ways. Label placement uses map coordinates and preserves previously accepted labels across data arrivals. Long roads can have more than one label, spaced apart. A pan usually translates the existing labels without recalculating their positions.

Click the dot beneath an area name to select the area, or right-click it for the feature menu. The dot disappears with the label. It adds no OSM node and drawing tools do not snap to it.

After the map stops moving for 350 ms, the editor requests JSON for missing zoom-16 cells, starting near the center. It skips loaded and in-flight cells and cancels downloads outside the current view. The editing API gets one request at a time, with at least 500 ms between starts, including subdivisions for dense areas. AtlasForge honors the server's Retry-After header even if you resume early. Without a retry time, HTTP 429 and 509 trigger a one-minute cooldown. Existing edits take precedence over incoming data.

## Controls

| Action | Shortcut or gesture |
| --- | --- |
| Pan | Right or middle drag in every tool. Left drag also pans in the world overview |
| Zoom at center | = or −, or keypad + or −. Hold Alt for two levels |
| Zoom around the pointer | Wheel |
| Search loaded OSM data on the map | Ctrl+F |
| Search OpenStreetMap worldwide | Ctrl+Shift+F |
| World overview | G or globe |
| Zoom in on the overview | Double-click |
| Edit a location from the overview | Shift + double-click |
| Select or move a node | 0, then click or drag. Alt-click picks a way through a node |
| Select an area | Click the dot beneath its name or use the shaded band inside the outline. The band stays 24 pixels wide through zoom 19 and widens smoothly to 64 pixels at zoom 23. Small and narrow areas are shaded throughout. Buildings draw and pick above other areas. Nodes and line features take priority over the band |
| Select multiple features | In Select mode, left-drag from empty space or an unselected edge. Shift-drag adds enclosed features. Shift-click toggles a feature |
| Move a selected way or group | Drag a selected edge or the interior of a selected area. Dragging a node moves just that vertex. Shared vertices stay connected |
| Feature actions | Right-click a node, edge or shaded area, or press the Menu key or Shift+F10 |
| Zoom to selection | Z |
| Step through vertices | [ and ] or Home and End. Shift+[ and Shift+] or Page Up and Page Down jump to the ends |
| Select parent way or child node | Ctrl+Up or Ctrl+Down. Backslash or Pause cycles through parent ways |
| Show vertex handles | Selected ways show handles even with Nodes off. In dense selections, hover over a way for its handles or zoom in to see more detail. With Nodes on, hover in Select mode to preview unselected ways |
| Add a point | 1 or N, then click. Space also selects or places at the pointer |
| Draw a way or area | 2 or W for a way, 3 for an area. Click successive vertices |
| Continue a line | A on an endpoint or line. Select both to resolve an ambiguous endpoint |
| Follow an existing way | F after snapping two consecutive draft vertices to it |
| Finish | Enter, double-click, or click the first vertex to close a ring |
| Bypass snapping | Hold Alt or Shift while placing a vertex or after starting a node drag |
| Insert a vertex | Double-click an edge in Select mode |
| Remove the last draft vertex | Backspace |
| Cancel drawing or deselect | Escape |
| Split ways | X on one or more vertices. Include a way in the selection to limit the split |
| Combine | Right-click a selected feature and choose **Combine**, or press C. Join connected lines, merge points, or unite areas that overlap or share a wall. Separate or nested areas form a multipolygon. Selected points transfer their tags to the result and are removed. If tags conflict, Combine lists the keys and values in a popup and leaves the selection unchanged. |
| Disconnect | D on a shared vertex or connected way |
| Extract tagged point | E, or Shift+E to leave relation membership in place |
| Reverse direction | V |
| Square corners, straighten, circularize | Q, S, O |
| Move or rotate | M or R, then move the pointer. Click or press Enter to apply, Escape to cancel |
| Reflect across the long or short axis | T or Y |
| Nudge selection | Arrow keys. Add Alt for a larger step |
| Scale selection | Shift+plus/minus. Add Alt for a larger step |
| Copy selection and paste at the pointer | Ctrl+C and Ctrl+V in the same editor window |
| Delete selection | Delete or Ctrl+Backspace. Deleting a way removes its vertices, including tagged nodes, unless a remaining way or relation uses them |
| Edit tags | Edits apply automatically. Enter applies a field edit immediately and inserts a new line in Tags |
| Find or change a feature preset | P while a feature is selected |
| Search and apply a preset | Ctrl+F to focus preset search, Ctrl+Enter to apply |
| Undo or redo | Ctrl+Z or Ctrl+Y (also Ctrl+Shift+Z) |
| Open, save a copy, export edits | Ctrl+O, Ctrl+S, Ctrl+Shift+S |

In **Select**, drag a node within 9 screen pixels of another way. A ring previews the connection. Nearby nodes take priority. Drop on a node to merge them, or on an edge to insert the dragged node into that way. The ways now share a vertex. Undo reverses the entire connection. Dragging ignores ways that already contain the node and their vertices.

**Point** selects a nearby node or inserts a point on an edge. **Way**, **Area** and line extensions also snap to edges. They update the other way only when you finish drawing. Hold **Alt** or **Shift** to bypass snapping, or turn it off under **Settings → Editing**.

Right-click a highlighted feature to act on the whole selection. The menu shows available actions and current shortcuts. Copy and zoom are near the top. Open **Transform** to move, rotate, flip or reshape features. Open **Geometry** to reverse direction, disconnect shared vertices or extract points. Right-click another feature to highlight it on the map and see its actions without opening the inspector. Dismissing the menu restores the previous selection. Choosing an action targets that feature. Left-click to inspect it. With several features selected, the inspector edits the group. Click empty space or the unshaded center of an area to deselect. Drag the inspector divider to widen long tag fields. A shared node moves for every way that uses it. New objects use negative IDs. Areas are closed ways, initially tagged `area=yes`. Add appropriate descriptive tags before using the data elsewhere.

These defaults follow [iD’s geometry shortcuts](https://github.com/openstreetmap/iD/blob/develop/data/shortcuts.json). To square a building, select its outline and press **Q**. Squaring fits perpendicular axes to the whole way. It leaves individual nodes, already squared outlines and shapes that would fold or overlap unchanged. Check shared walls after reshaping. Undo restores the entire operation.

### Relations

Use **Combine** on separate areas that describe one feature. AtlasForge keeps the ways and node IDs, moves the outer ways’ tags to a [multipolygon](https://wiki.openstreetmap.org/wiki/Relation:multipolygon) and selects it. Outlines are `outer`, holes are `inner`, and islands inside holes are outer again. Independently tagged holes keep their tags. Areas touching at just a corner remain separate members. Overlaps and shared walls merge into a single way when they form a simple outline. Splitting an area creates a multipolygon made of open ways.

- Hover over a multipolygon ribbon to highlight the area. Click the ribbon or a boundary line to inspect the relation. Alt-click the line to edit its member way. Hover over a member in the inspector to highlight it. Click the member to inspect it and use **Relations** to go back to its parent. **Z** frames loaded members.
- With **Live data** on, click a **Not loaded** member to fetch it by type and ID from the [OpenStreetMap editing API](https://wiki.openstreetmap.org/wiki/API_v0.6), select it and zoom to the available geometry. Live then downloads the surrounding map normally. Existing edits are preserved. Paused and local maps do not request missing members. A relation made entirely of child relations may have no coordinates in its response. Open a child member to continue.
- Choose **View → Browse relations** to search loaded relations by name, type or ID. Select features and right-click **Add to relation…** to join an existing relation or enter a new type such as `route` or `site`. Edit tags in the inspector.
- Click the member count to expand or collapse the list. Lists with more than three members start collapsed. Role edits save when you leave the field or press Enter. Use ↑ and ↓ to reorder members. Routes can have repeated members. Use × to remove a membership. **Delete relation only** keeps the members and removes the relation and its tags. Remove parent memberships first.
- For complete closed ways, leave the role blank when adding to a multipolygon to infer it from nesting. If roles disagree with the geometry, the inspector offers to set them together. Review the counts before applying. Partial downloads keep missing references. Load the remaining data before adjusting an incomplete boundary.

See the [OSM relation model](https://wiki.openstreetmap.org/wiki/Relation) and [route conventions](https://wiki.openstreetmap.org/wiki/Relation:route) for member types, roles and order.

## Validate map data

Click **Validation** at the bottom left to open the resizable panel on the left. The count updates after edits, undo and redo, even while the panel is closed. Moving a corner checks the ways and multipolygons that use it. Removing a way also checks for newly unused nodes.

The panel is built into AtlasForge. **OSM validation rules** supplies the default checks. Other plugins can [add or replace checks](PLUGINS.md#add-validation-rules). If no rules are enabled, the panel stays available and the scan button is disabled.

Choose **Validate all loaded data** to check an existing file or downloaded area. The scan runs in the background. If the map changes during a scan, run it again. Later downloads can resolve incomplete references. Scan again to include new areas.

Expand a category to review its issues. Each heading shows the severity and count, with errors first. The panel remembers expanded categories while you edit or rescan the same document. Scroll through all issues in an expanded category.

Click an issue to select its object and center the available geometry between the panels. Read or edit tags in the inspector on the right while keeping the issue list open. Click **Validation** again to hide the list. Validation is advisory and leaves saving and export unchanged.

**The bundled checks run locally.** Neither automatic checks nor manual scans send your map, edits or tags to a service. Link checks only inspect the text. Live map downloads are separate.

AtlasForge adapts [iD validation checks](https://github.com/openstreetmap/iD/tree/60b1af096c6635c1d23d37a69a6e8d2f43d45e06/modules/validations) to the loaded map. Results can differ from iD. Suggestions never change tags automatically.

- **Disconnected roads** groups roads and paths linked by shared nodes. Click a result to select the whole group. Entrances and roads reaching unloaded live tiles suppress the warning. To keep edits responsive, the search skips groups over 50 features or 5,000 vertex visits. Local extracts have no download boundaries, so check the edge of the file before changing a road.
- **Almost junctions** checks whether extending a road endpoint by up to 5 m would meet another segment. **Crossing ways** checks roads, railways, waterways, runways and buildings, taking bridges, tunnels and levels into account. Review the actual crossing before joining ways. **Impossible one-ways** checks entry and exit directions, including reversed ways.
- Geometry checks flag unusually close points and vertices, nearly square buildings and invalid rings. With Presets enabled, the validator also checks geometry against exact single-tag presets. Use `nonsquare=yes` only for intentionally skewed buildings.
- Tag checks include missing classifications, contradictory tags, generic names, invalid links and email addresses, possible private contact information and incompatible sources. The 496 deprecated-tag rules come from `dist/deprecated.min.json` in [iD Tagging Schema 7.4.0](https://www.npmjs.com/package/@openstreetmap/id-tagging-schema/v/7.4.0). They ship with the editor independently of preset updates.

Other checks include empty or oversized tags, untagged objects without parents, overlapping consecutive nodes, open buildings and invalid areas. A download can omit distant relation members. AtlasForge skips multipolygon geometry checks until the needed ways and nodes are loaded. Missing local references still count as errors.

## Review unsaved changes

Click **Changes** in the bottom bar to open the resizable right panel. The list shows each unsaved feature with a tag preview. Hover over a row for details. Moved nodes are marked **Moved**. Click a row to select the node or way. In editing mode, the camera stays put when the feature’s center is within the middle third of the visible map on both axes. Otherwise the map recenters on the feature. Deleted objects have no current selection, so clicking one centers its last saved location. Select the Inspector tab to return to the tags of the selected feature, or move Changes to another edge to see both panels.

Click the **Revert** arrow on the right of a row to undo its unsaved changes since opening or saving. This removes an addition, restores a deletion or resets a modified feature. Revert a way to include its grouped node edits, or expand it to revert one node. A shared node affects all ways that use it. Reverting a way keeps new nodes still needed by other features. If removing a vertex would leave an invalid way, revert the way as a group. **Ctrl+Z** undoes a revert in one step.

Turn on **Show all changes on map** to compare edits while you pan and zoom. Mint marks additions and gold marks changes. Dashed orange marks show deleted features and previous geometry. Edited vertices highlight their ways. When every vertex shifts by the same amount, one dashed line connects the old and new centers of the way. When you reshape a way, each moved vertex gets its own line. Standalone points keep their circles and individual movement lines. The overlay is visible while the panel is open.

Use the arrow beside a way to expand its node edits. Clicking the way or an individual node selects it. Standalone points appear in the main list. Shared vertices appear under each affected way, and the total counts each edited object once. A way shown only to group node edits adds nothing to that count. Finish a drawing to include it. Undo and redo update the count. **Save** resets the comparison and **Export** leaves it intact.

## Data and limits

- Restoring an unmodified object's original content by hand clears its export entry, even after saving during the session. Reopening a file with an existing `modify` marker keeps that edit queued because the file lacks the original server version's content. Undo and redo stop if a newly loaded way or relation still needs an object the step would remove.
- Open OSM XML, including `.osm.gz`. Saving writes a fresh `.osm` snapshot, including action markers and object versions. Export writes `.osc` create, modify and delete groups for review. The export covers all pending edits, including edits saved in the workspace. Exporting does not mark the workspace saved.
- No login, changeset upload, conflict resolution or PBF support is included. Review changes against current server data in an established editor before contributing. A download may omit dependencies outside its bounding box. Deletion checks cover loaded references only.
- Relation members and tags round-trip through XML. Closed multipolygon rings show a tinted ribbon on the area side of each edge. VectorMap uses iD patterns for woods, grass, scrub, wetlands, water, beaches, farms, golf, cemeteries, construction, quarries and landfills. Tree and wetland types have distinct symbols. Buildings and building parts stay plain. Courtyards and other holes stay clear. Boundaries and multipolygons tagged `area=no` show outlines only. Route ways have a purple overlay. Other relation types highlight their loaded members on selection. As soon as two consecutive nodes of a multipolygon way load, a one-sided ribbon appears. Its side is estimated from the available bends and member role and can change as more data loads. Each closed ring uses its actual interior, even if other members are missing. A closed clearing can show its ribbon before the outer boundary arrives. There is no specialized turn restriction or transit validation. Closed-way styling uses tag heuristics. Lengths and areas are local approximations. The map uses Web Mercator, limited to about ±85.05° latitude. Avoid polar and antimeridian edits.
- XML is serialized from the editor model. Full saves retain available contributor names, changeset numbers and timestamps. Change exports omit those fields. Both formats omit bounds and unknown extensions. Unmoved polar nodes retain their original coordinates even when displayed at the projection limit. Keep original files separately.
- Incoming data fills missing IDs, keeping existing edits and deletions. Existing IDs are not refreshed in place. Downloaded data and history remain in memory for the session. Use local extracts for very dense cells that exceed the server response limit.

## Rendering and measurements

The GPU draws cached polygon triangles and instanced line and node quads with antialiased edges. The renderer culls spatial chunks, keeps a small offscreen margin and only rebuilds affected batches. Worker threads parse responses and triangulate geometry. The UI merges live data incrementally and uses a separate fine grid for picking. Zooming changes shader uniforms. Coordinates stay double precision until localized to a chunk.

The following 0.2 Windows measurements used an NVIDIA GeForce RTX 4070 Ti, a 1070 × 804 map viewport, ANGLE/D3D11 and 100 scripted pan intervals per scene. The diagnostic waits for the GPU. These are offscreen application frame intervals including scheduling.

| Scene | Load and index | Pan median | Pan 95th percentile |
| --- | ---: | ---: | ---: |
| Synthetic grid, 409,600 nodes and 102,400 rectangular ways | 1,253 ms | 15.55 ms | 31.61 ms |
| Live Chicago, four API cells and 19,000 objects | 2.4 s including network | 15.56 ms | 31.62 ms |

Synthetic timing includes generation and indexing but no XML or network. The grid has simple buildings with no labels. Live panning measurements start after the four cells arrive. Hardware load, geometry, labels, viewport size, network and drivers affect the results.

The live test used the release build during development. The same four areas took about 6 seconds with the original sequential loader. The offline measurements used the final Windows package. A repeat synthetic comparison on the same machine recorded median pan intervals of 15.57 ms with 0.1 and 15.59 ms with 0.2. The loading improvement concerns live data retrieval.

## Project structure

Open **AtlasForge.slnx** for the application, libraries, plugins and tests. The desktop executable keeps its project file at the root so the existing run, watch and bundle commands still work.

| Project | Responsibility | Project references |
| --- | --- | --- |
| `src/Core` | OSM features, editing history, file I/O, network helpers, camera and spatial index | None |
| `src/Rendering` | Mesh construction, OpenGL resources, raster math, label layout and the overlay surface | Core |
| `src/Desktop/AtlasForge.PluginApi.csproj` | Window, public API including `ISnappingService`, plugin loader, settings and development hooks | Core, Rendering |
| `src/Desktop/Plugins/Bundled/*` | One feature and manifest per DLL | PluginApi and declared provider projects |
| `AtlasForge.csproj` | Application startup, packaging and offscreen diagnostics | PluginApi and the plugin projects used by diagnostics |
| `tests/AtlasForge.Tests` | Headless xUnit regression tests | Libraries and plugins |

Core uses Avalonia coordinates and dispatching. Rendering exposes controls and accepts a snapshot of editing state through `OverlayState`. The desktop wires these together. Preset archives live under `assets/`. The renderer has no reference to the editor window.

### Run and debug in VS Code

Open the folder containing `AtlasForge.csproj` and install Microsoft's C# extension. In **Run and Debug**, select **AtlasForge Desktop** and press **F5**. Use **Ctrl+F5** to run without debugging. Both build the desktop project with shader hot reload enabled.

If an older launch selection reports missing `hostpolicy.dll` under `src/Rendering`, switch to **AtlasForge Desktop**. The rendering project is a class library and has no standalone runtime configuration.

### Shader editing in VS Code

Open the folder containing `AtlasForge.slnx` and install **WebGL GLSL Editor** (`raczzalan.webgl-glsl-editor`) from the workspace recommendations. If the prompt is dismissed, search for `@recommended` under Extensions. This extension provides GLSL syntax highlighting and formatting for `.glsl`, `.vert` and `.frag` files. Save to format, or run **Format Document**. The workspace disables WebGL diagnostics because the shader stages receive their desktop or GLES headers at runtime. Run the GPU smoke check to verify compilation.

Choose **Terminal → Run Task → AtlasForge: Run with shader hot reload**. Any Debug launch also works, including `dotnet watch run`. Zoom to 15.5 or higher so the editable geometry is visible. The world overview uses raster tiles.

Save a stage in `src/Desktop/Plugins/Bundled/VectorMap/Shaders/` or `src/Desktop/Plugins/Bundled/Imagery/Shaders/` to redraw the map automatically. Try `line.frag` for roads and nodes or `fill.frag` for polygons. The renderer also watches the active header, `es.glsl` for OpenGL ES or `desktop.glsl` for desktop OpenGL. If compilation or linking fails, the map keeps the last working shaders. Hover over the error banner for details, then save a correction to retry.

Run `dotnet run --project AtlasForge.csproj --configuration Debug -- --smoke --shaders` to check live changes, error handling and recovery on the GPU using temporary copies of the shaders. Release builds use embedded shaders and require a rebuild.

### Adding rendering features

Each GPU plugin owns its GLSL files. The build embeds each shader pair in its owning plugin DLL. The rendering library supplies the shared headers in `src/Rendering/Shaders/`. Each pair shares a name, with a vertex stage (`.vert`) and a fragment stage (`.frag`). The compiler selects the OpenGL 3.3 or GLES 3.0 preamble at runtime. Keep version directives in the two profile files.

See [Draw on the GPU](PLUGINS.md#draw-on-the-gpu) for a working plugin, pass ordering, shader overrides and cleanup.

## Styling and assets

| Edit | Location |
| --- | --- |
| Toolbar and inspector icons | [assets/icons](assets/icons) |
| Window, panel, text and button colors | [Theme.cs](src/Desktop/UI/Theme.cs) |
| Typography, control sizes, click targets and UI timers | [UiMetrics.cs](src/Desktop/UI/UiMetrics.cs) |
| Road, fill and point colors | [MapColors.cs](src/Desktop/Plugins/Bundled/VectorMap/MapColors.cs) |
| Line widths, outlines and dash patterns | [StrokeStyles.cs](src/Desktop/Plugins/Bundled/VectorMap/StrokeStyles.cs) |
| Zoom visibility, label spacing and rendering budgets | [RenderMetrics.cs](src/Rendering/Styles/RenderMetrics.cs) |
| Camera and spatial grid | [MapDefaults.cs](src/Core/Map/MapDefaults.cs) |
| OSM classification, names, tag limits, relation roles and formats | [Core OSM helpers](src/Core/Osm) |
| Request concurrency, limits and timing | [DownloadLimits.cs](src/Core/IO/DownloadLimits.cs) |

Use one 24 × 24 SVG per icon. Give the file a unique lowercase name and place its outline in a single path element. Multiple subpaths are fine. The app reads the path's `d` attribute and applies its own stroke and theme color. Flatten transforms before saving. Call `Icon("globe")` for `globe.svg`. The build embeds all icon files so the executable needs no separate assets folder.

### Automatic formatting

Run `dotnet tool restore` once in the source root. Open this folder in VS Code and install the recommended CSharpier extension to enable format on save for C#. The project pins the formatter version in `dotnet-tools.json`.

- `dotnet csharpier format .` applies formatting across the repository.
- `dotnet csharpier check .` checks formatting without changing files.
- `dotnet test AtlasForge.slnx` builds with the declaration rule, compiles the bundled plugins as independent DLLs and tests their import and activation alongside the unit tests.

Use one field or local variable per declaration. The compiler reports Roslynator RCS1081 for grouped declarations such as `int x, y;`. Split these or apply the analyzer's quick fix in your editor. CSharpier puts separate statements on their own lines. The project-wide settings live in `.editorconfig` and `.csharpierrc.json`.

## Develop with Hot Reload

Install the .NET 10 SDK. On Windows, double-click `dev.cmd`. On Windows or Linux you can also run this command from the folder containing `AtlasForge.csproj`.

```sh
dotnet watch run
```

Keep the terminal open and save a C# edit. For a quick check, zoom in to a building, then change the building outline width in `StrokeStyles.Building` in `src/Desktop/Plugins/Bundled/VectorMap/StrokeStyles.cs`. The Debug build refreshes the map and labels in the open window. Undo the source change and save again to restore the width. Compatible updates keep the document, undo history and camera in place. The inspector skips its rebuild while it has keyboard focus or pending tag edits.

Hot Reload updates method bodies. Rebuild and restart after changing constants, embedded icons or startup-only controls. Save map edits first, then press **Ctrl+R** in the watch terminal to rebuild and restart. **Ctrl+C** stops the watcher. The published executables do not watch source files.

If file changes go unnoticed on a shared drive, set `DOTNET_USE_POLLING_FILE_WATCHER=1` before starting. If the watcher stalls connecting to the app, run it from a regular local terminal with named pipe access. See [dotnet watch](https://learn.microsoft.com/dotnet/core/tools/dotnet-watch).

## Build and test

Use the .NET 10 SDK in this source directory.

```sh
dotnet build AtlasForge.slnx -c Release
dotnet test AtlasForge.slnx -c Release --no-build
dotnet run -c Release -- --smoke --startup
dotnet run -c Release -- --test
dotnet run -c Release -- --smoke
dotnet run -c Release -- --smoke --presets --detail --imports
dotnet run -c Release -- --smoke --stress
dotnet run -c Release -- --smoke --stress --wide
dotnet run -c Release -- --smoke --world --offline
dotnet publish AtlasForge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
dotnet publish AtlasForge.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

The `--smoke --presets --detail --imports` test creates a temporary profile, excludes bundled discovery, imports and approves all fourteen plugin DLLs, exercises the editor and checks shutdown. The regular smoke run uses bundled discovery. To test the same sources built against the packaged public SDK, follow [Verify all fourteen plugins](PLUGINS.md#verify-all-fourteen-plugins-against-the-packaged-sdk). See [SDK packaging](PLUGINS.md#build-without-a-source-checkout) for the local NuGet feed.

The xUnit suite runs offline after restore without a desktop or GPU. The additional executable self-check covers projection, tile coverage, JSON, picking, shared-node styling, label stability, edits, overlap behavior, undo, deletion, XML and change export. The smoke test needs a desktop and GPU. It runs the editor offscreen and checks rendering, editing interactions and overview transitions. Diagnostics append to `results.txt` and overwrite `preview.png` in the working directory. Use a writable scratch folder. Passing an OSM XML path as the sole argument opens it with editable data downloads paused.

## Credits

Map data © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright), available under the [Open Database License 1.0](https://opendatacommons.org/licenses/odbl/1-0/). See [third-party notices](THIRD-PARTY.txt) for runtime, font and library credits.
