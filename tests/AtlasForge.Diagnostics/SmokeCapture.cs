using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    void CaptureMenu(Flyout flyout, string file)
    {
        var content = (Control)flyout.Content!;
        var presenter = content.GetVisualAncestors().OfType<FlyoutPresenter>().First();
        using var bitmap = new RenderTargetBitmap(
            new((int)presenter.Bounds.Width, (int)presenter.Bounds.Height)
        );
        bitmap.Render(presenter);
        bitmap.Save(file);
    }

    void CaptureToolbar(WrapPanel buildingBar, string name)
    {
        UpdateLayout();
        var card = buildingBar.GetVisualAncestors().OfType<Border>().First();
        using var image = new RenderTargetBitmap(
            new((int)Math.Ceiling(card.Bounds.Width), (int)Math.Ceiling(card.Bounds.Height))
        );
        image.Render(card);
        image.Save(name);
    }
}
