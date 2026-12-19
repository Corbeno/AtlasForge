using System.Reflection.Metadata;
using System.Text.RegularExpressions;

namespace AtlasForge;

/// <summary>Identifies a plugin independently of its file name. Use a stable, unique ID.</summary>
/// <param name="id">Unique, stable ID starting with a letter. Use ASCII letters, digits, dots, underscores and hyphens. Maximum 100 characters, no trailing dot.</param>
/// <param name="name">Display name in Settings.</param>
/// <param name="version">Three numbers separated by dots, such as 1.0.0.</param>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class AtlasPluginAttribute(string id, string name, string version) : Attribute
{
    /// <summary>Stable identifier used by dependencies and settings.</summary>
    public string Id => id;

    /// <summary>Display name in settings.</summary>
    public string Name => name;

    /// <summary>Three-part numeric release version.</summary>
    public string Version => version;

    /// <summary>Publisher shown before the user approves the DLL.</summary>
    public string Author { get; set; } = "";

    /// <summary>Short explanation of the plugin.</summary>
    public string Description { get; set; } = "";
}

/// <summary>Require an enabled, compatible plugin to configure first.</summary>
/// <param name="id">Exact manifest ID of the plugin that must start first.</param>
/// <param name="version">Accepted versions, for example &gt;=1.0.0 &lt;2.0.0. The default * accepts any version.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RequiresPluginAttribute(string id, string version = "*") : Attribute
{
    /// <summary>Provider plugin ID.</summary>
    public string Id => id;

    /// <summary>Version constraints, such as &gt;=1.0.0.</summary>
    public string Version => version;
}

/// <summary>Use a compatible provider when available. Keep your plugin usable without it.</summary>
/// <param name="id">Exact provider ID. Use Editor.HasDependency before calling optional code.</param>
/// <param name="version">Accepted versions, for example &gt;=1.0.0 &lt;2.0.0. The default * accepts any version.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class OptionalPluginAttribute(string id, string version = "*") : Attribute
{
    /// <summary>Provider plugin ID.</summary>
    public string Id => id;

    /// <summary>Version constraints, such as &gt;=1.0.0.</summary>
    public string Version => version;
}

/// <summary>Supported SDK version range.</summary>
/// <param name="version">Supported SDK versions, for example &gt;=1.0.0 &lt;2.0.0. An incompatible plugin is blocked before loading.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class RequiresApiAttribute(string version) : Attribute
{
    /// <summary>Version or constraint.</summary>
    public string Version { get; } = version;
}

/// <summary>Configure before this plugin if enabled.</summary>
/// <param name="id">ID of the plugin to configure later if enabled. This does not require it or grant access to its types.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LoadBeforeAttribute(string id) : Attribute
{
    /// <summary>Stable identifier.</summary>
    public string Id { get; } = id;
}

/// <summary>Configure after this plugin if enabled.</summary>
/// <param name="id">ID of the plugin to configure first if enabled. This does not require it or grant access to its types.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LoadAfterAttribute(string id) : Attribute
{
    /// <summary>Stable identifier.</summary>
    public string Id { get; } = id;
}

/// <summary>Offer a versioned capability.</summary>
/// <param name="id">Shared name of the capability, such as atlas.snapping. Also register its service in Configure.</param>
/// <param name="version">Version of the capability, such as 1.0.0. It can differ from your plugin version.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ProvidesCapabilityAttribute(string id, string version) : Attribute
{
    /// <summary>Stable identifier.</summary>
    public string Id { get; } = id;

    /// <summary>Version or constraint.</summary>
    public string Version { get; } = version;
}

/// <summary>Require a provider of this capability.</summary>
/// <param name="id">Capability the host must find a provider for. Resolve it with Editor.GetCapability.</param>
/// <param name="version">Accepted versions, for example &gt;=1.0.0 &lt;2.0.0. The default * accepts any version.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RequiresCapabilityAttribute(string id, string version = "*") : Attribute
{
    /// <summary>Stable identifier.</summary>
    public string Id { get; } = id;

    /// <summary>Version or constraint.</summary>
    public string Version { get; } = version;
}

/// <summary>Use a capability when available.</summary>
/// <param name="id">Capability to request when available. Handle a null result from Editor.GetCapability.</param>
/// <param name="version">Accepted versions, for example &gt;=1.0.0 &lt;2.0.0. The default * accepts any version.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class OptionalCapabilityAttribute(string id, string version = "*") : Attribute
{
    /// <summary>Stable identifier.</summary>
    public string Id { get; } = id;

    /// <summary>Version or constraint.</summary>
    public string Version { get; } = version;
}

internal sealed record Dependency(string Id, string Range, bool Optional, bool Capability = false)
{
    public bool Matches(Version version)
    {
        if (Range == "*")
            return true;
        var constraints = Range.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (constraints.Length == 0)
            throw new InvalidDataException("Empty version range.");
        var matches = true;
        foreach (var part in constraints)
        {
            var raw = part.TrimStart('>', '<', '=');
            var target = PluginManifest.ParseVersion(raw);
            matches &= part[..(part.Length - raw.Length)] switch
            {
                "" or "=" => version == target,
                ">=" => version >= target,
                "<=" => version <= target,
                ">" => version > target,
                "<" => version < target,
                _ => throw new InvalidDataException($"Invalid version range: {Range}"),
            };
        }
        return matches;
    }
}

internal sealed record PluginManifest(
    string Id,
    string Name,
    Version Version,
    string Author,
    string Description,
    IReadOnlyList<Dependency> Dependencies
)
{
    public Dictionary<string, Version> Capabilities { get; init; } = new();
    public List<string> Before { get; init; } = [];
    public List<string> After { get; init; } = [];
    public string Api { get; init; } = "*";
    public bool Compatible => new Dependency("SDK", Api, false).Matches(PluginHost.ApiVersion);

    internal static Version ParseVersion(string text) =>
        Regex.IsMatch(text, @"\A[0-9]+\.[0-9]+\.[0-9]+\z") && Version.TryParse(text, out var version)
            ? version
            : throw new InvalidDataException($"Invalid plugin version: {text}");

    static string Identifier(string id) =>
        Regex.IsMatch(id, @"\A[A-Za-z][A-Za-z0-9_.-]{0,99}\z") && !id.EndsWith('.')
            ? id
            : throw new InvalidDataException("Invalid plugin ID.");

    // Read the fixed string arguments and named string properties from metadata without loading any plugin.
    public static PluginManifest Read(MetadataReader reader)
    {
        PluginManifest? manifest = null;
        var dependencies = new List<Dependency>();
        var capabilities = new Dictionary<string, Version>();
        var before = new List<string>();
        var after = new List<string>();
        string? api = null;
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attr = reader.GetCustomAttribute(handle);
            if (attr.Constructor.Kind != HandleKind.MemberReference)
                continue;
            var parent = reader.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent;
            if (parent.Kind != HandleKind.TypeReference)
                continue;
            var type = reader.GetTypeReference((TypeReferenceHandle)parent);
            if (reader.GetString(type.Namespace) != "AtlasForge")
                continue;
            var kind = reader.GetString(type.Name);
            if (
                kind
                is not (
                    nameof(AtlasPluginAttribute)
                    or nameof(RequiresPluginAttribute)
                    or nameof(OptionalPluginAttribute)
                    or nameof(RequiresApiAttribute)
                    or nameof(LoadBeforeAttribute)
                    or nameof(LoadAfterAttribute)
                    or nameof(ProvidesCapabilityAttribute)
                    or nameof(RequiresCapabilityAttribute)
                    or nameof(OptionalCapabilityAttribute)
                )
            )
                continue;
            var blob = reader.GetBlobReader(attr.Value);
            if (blob.ReadUInt16() != 1)
                throw new InvalidDataException("Invalid manifest attribute.");
            var raw = blob.ReadSerializedString() ?? "";
            if (kind == nameof(RequiresApiAttribute))
            {
                if (api != null || blob.ReadUInt16() != 0 || blob.RemainingBytes != 0)
                    throw new InvalidDataException("Invalid SDK requirement.");
                api = raw;
                new Dependency("SDK", api, false).Matches(PluginHost.ApiVersion);
                continue;
            }
            var id = Identifier(raw);
            if (kind == nameof(AtlasPluginAttribute))
            {
                var name = blob.ReadSerializedString();
                if (manifest != null || string.IsNullOrWhiteSpace(name))
                    throw new InvalidDataException("Expected one named manifest.");
                var version = ParseVersion(blob.ReadSerializedString() ?? "");
                var properties = new Dictionary<string, string>();
                var count = blob.ReadUInt16();
                for (var i = 0; i < count; i++)
                {
                    if (blob.ReadByte() != 0x54 || blob.ReadByte() != 0x0e)
                        throw new InvalidDataException("Expected a string property.");
                    properties.Add(blob.ReadSerializedString()!, blob.ReadSerializedString() ?? "");
                }
                manifest = new(
                    id,
                    name,
                    version,
                    properties.GetValueOrDefault("Author", ""),
                    properties.GetValueOrDefault("Description", ""),
                    dependencies
                );
            }
            else if (
                kind
                is nameof(LoadBeforeAttribute)
                    or nameof(LoadAfterAttribute)
                    or nameof(ProvidesCapabilityAttribute)
            )
            {
                if (kind == nameof(ProvidesCapabilityAttribute))
                    capabilities.Add(id, ParseVersion(blob.ReadSerializedString() ?? ""));
                else
                    (kind == nameof(LoadBeforeAttribute) ? before : after).Add(id);
                if (blob.ReadUInt16() != 0)
                    throw new InvalidDataException("Invalid plugin declaration.");
            }
            else
            {
                var dependency = new Dependency(
                    id,
                    blob.ReadSerializedString() ?? "",
                    kind is nameof(OptionalPluginAttribute) or nameof(OptionalCapabilityAttribute),
                    kind is nameof(RequiresCapabilityAttribute) or nameof(OptionalCapabilityAttribute)
                );
                dependency.Matches(new Version(0, 0, 0));
                if (
                    blob.ReadUInt16() != 0
                    || dependencies.Any(d => d.Id == id && d.Capability == dependency.Capability)
                )
                    throw new InvalidDataException($"Duplicate or invalid dependency: {id}");
                dependencies.Add(dependency);
            }
            if (blob.RemainingBytes != 0)
                throw new InvalidDataException("Unexpected manifest data.");
        }
        return (
            manifest ?? throw new InvalidDataException("Missing [assembly: AtlasPlugin(...)] manifest.")
        ) with
        {
            Capabilities = capabilities,
            Before = before,
            After = after,
            Api = api ?? "*",
        };
    }
}
