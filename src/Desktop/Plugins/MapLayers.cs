using Avalonia.Controls;
using Avalonia.Media;

namespace AtlasForge;

/// <summary>Describes the visible interior band for picking and highlighting filled areas.</summary>
public interface IAreaStyle
{
    /// <summary>Width in logical pixels at this zoom. Return zero for outlines only.</summary>
    double Inset(double zoom);
}

/// <summary>Independent map content. Use ViewChanged for downloads and Draw for optional map graphics.</summary>
public interface IMapLayer
{
    /// <summary>Update visible data. Respect Editor.IsLocal and cancel work for old views.</summary>
    void ViewChanged(Editor editor) { }

    /// <summary>Draw above base tiles and below overlays, in logical pixels.</summary>
    void Draw(Editor editor, DrawingContext context) { }

    /// <summary>Cancel requests and discard cached document references on hide, replacement and close.</summary>
    void Reset() { }
}

/// <summary>Visibility and opacity of one additional layer in this window. Change on the UI thread.</summary>
public sealed class MapLayer
{
    internal MapLayer(
        string id,
        PluginEntry owner,
        IMapLayer layer,
        Editor editor,
        string title,
        string attribution,
        bool visible
    )
    {
        Id = id;
        Owner = owner;
        Source = layer;
        window = editor;
        Title = title;
        Attribution = attribution;
        this.visible = visible;
    }

    readonly Editor window;
    internal PluginEntry Owner { get; }
    internal IMapLayer Source { get; }

    /// <summary>Registration ID.</summary>
    public string Id { get; }

    /// <summary>Name in the View menu.</summary>
    public string Title { get; }

    /// <summary>Credit displayed while visible.</summary>
    public string Attribution { get; }
    bool visible;
    double opacity = 1;
    internal event Action? Changed;

    /// <summary>Hidden layers stop receiving view and draw callbacks.</summary>
    public bool Visible
    {
        get => visible;
        set
        {
            if (value == visible)
                return;
            visible = value;
            if (value)
                Update();
            else
                Reset();
            Changed?.Invoke();
            window.Surface.InvalidateVisual();
        }
    }

    /// <summary>Drawing opacity from zero through one.</summary>
    public double Opacity
    {
        get => opacity;
        set
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            opacity = Math.Clamp(value, 0, 1);
            Changed?.Invoke();
            window.Surface.InvalidateVisual();
        }
    }

    internal void Reset()
    {
        try
        {
            Source.Reset();
        }
        catch (Exception ex)
        {
            Owner.Fail(ex);
        }
    }

    internal void Update()
    {
        if (Visible)
            Owner.Attempt("view/" + Id, () => Source.ViewChanged(window));
    }

    internal void Draw(DrawingContext dc)
    {
        if (!Visible || Opacity == 0)
            return;
        using var scope = dc.PushOpacity(Opacity);
        Owner.Attempt("draw/" + Id, () => Source.Draw(window, dc));
    }
}

public sealed partial class PluginBuilder
{
    internal readonly Dictionary<
        string,
        (int Order, string Title, IMapLayer Source, string Attribution, bool Visible)?
    > Layers = new();

    /// <summary>Add an independent data or drawing layer to View. Lower orders draw first. Include required credits.</summary>
    public void Layer(
        string id,
        string title,
        IMapLayer source,
        int order = 100,
        string attribution = "",
        bool visible = true
    ) => Layers[id] = (order, title, source, attribution, visible);

    /// <summary>Suppress a previously registered map layer.</summary>
    public void RemoveLayer(string id) => Layers[id] = null;
}

partial class Editor
{
    /// <summary>Additional data and drawing layers in paint order. Available from Ready.</summary>
    public IReadOnlyList<MapLayer> Layers { get; private set; } = [];

    void InitializeLayers() =>
        Layers = plugins
            .Resolve(p => p.Layers)
            .OrderBy(x => x.Item.Order)
            .Select(x => new MapLayer(
                x.Id,
                x.Owner,
                x.Item.Source,
                this,
                x.Item.Title,
                x.Item.Attribution,
                x.Item.Visible
            ))
            .ToArray();

    Control LayerControls(MapLayer layer)
    {
        var check = new CheckBox { Content = layer.Title, IsChecked = layer.Visible };
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 1,
            Value = layer.Opacity,
            Width = 110,
        };
        check.IsCheckedChanged += (_, _) => layer.Visible = check.IsChecked == true;
        slider.ValueChanged += (_, _) => layer.Opacity = slider.Value;
        layer.Changed += () =>
        {
            check.IsChecked = layer.Visible;
            slider.Value = layer.Opacity;
        };
        return Ui.Columns("*,Auto", check, slider);
    }
}
