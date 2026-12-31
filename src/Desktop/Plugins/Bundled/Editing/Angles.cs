using Avalonia;
using Avalonia.Controls;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    bool angles;
    CheckBox? angleToggle;

    void SetAngles(bool value)
    {
        if (angles == value)
            return;
        angles = value;
        if (angleToggle != null)
            angleToggle.IsChecked = value;
        editor.SetPreference("editing.angles", value);
        RefreshHint();
        editor.Surface.InvalidateVisual();
    }

    double EdgeRadius => UiMetrics.InsertRadius / editor.Camera.Scale;
}

internal sealed partial class FeatureEdit
{
    public static Point AngleSnap(Point origin, Point p, double basis)
    {
        var delta = p - origin;
        const double step = Math.PI / 4;
        var angle = basis + Math.Round((Geometry.Angle(delta) - basis) / step) * step;
        return origin + Geometry.Rotate(new(Geometry.Length(delta), 0), angle);
    }
}
