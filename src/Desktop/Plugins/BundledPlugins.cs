using System.Reflection;
using System.Runtime.Loader;

namespace AtlasForge;

internal static class BundledPlugins
{
    // Only these files in the application install directory are trusted as bundled.
    internal static readonly string[] Names =
    [
        "AtlasForge.Bundled.Files",
        "AtlasForge.Bundled.Changes",
        "AtlasForge.Bundled.Validation",
        "AtlasForge.Bundled.ValidationPanel",
        "AtlasForge.Bundled.Snapping",
        "AtlasForge.Bundled.Live",
        "AtlasForge.Bundled.Navigation",
        "AtlasForge.Bundled.Search",
        "AtlasForge.Bundled.Editing",
        "AtlasForge.Bundled.Transform",
        "AtlasForge.Bundled.Refinement",
        "AtlasForge.Bundled.Clipboard",
        "AtlasForge.Bundled.GeometryTools",
        "AtlasForge.Bundled.AreaTools",
        "AtlasForge.Bundled.Topology",
        "AtlasForge.Bundled.Relations",
        "AtlasForge.Bundled.Tags",
        "AtlasForge.Bundled.Presets",
        "AtlasForge.Bundled.VectorMap",
        "AtlasForge.Bundled.Display",
        "AtlasForge.Bundled.Imagery",
        "AtlasForge.Bundled.Shortcuts",
        "AtlasForge.Bundled.Buildings",
    ];

    internal static string PathFor(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Bundled", name + ".dll");

    public static List<PluginEntry> Create() => new PluginStore(Path.GetTempPath(), true).Entries;

    internal static Assembly? ResolveDiagnostic(AssemblyLoadContext context, AssemblyName name) =>
        name.Name is string id && Names.Contains(id) ? context.LoadFromAssemblyPath(PathFor(id)) : null;
}
