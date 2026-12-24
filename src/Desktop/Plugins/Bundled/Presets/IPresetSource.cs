using Avalonia.Controls;

namespace AtlasForge;

/// <summary>Lets the inspector use tagging data when a preset provider is enabled.</summary>
public interface IPresetSource
{
    /// <summary>Inspector control to anchor the preset dropdown to while attached.</summary>
    Control? PickerAnchor { get; set; }

    /// <summary>Loaded catalog, or null while loading.</summary>
    PresetCatalog? Catalog { get; }

    /// <summary>Raised when a catalog becomes available or changes.</summary>
    event Action<PresetCatalog>? Changed;
}
