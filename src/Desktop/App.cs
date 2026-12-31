using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.OpenGL;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AtlasForge;

class App(Func<Window> createWindow) : Application
{
    internal static int Run(string[] args, Func<Window> createWindow) =>
        AppBuilder
            .Configure(() => new App(createWindow))
            .UsePlatformDetect()
            .WithInterFont()
            .With(
                new Win32PlatformOptions
                {
                    RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl],
                }
            )
            .With(
                new X11PlatformOptions
                {
                    RenderingMode = [X11RenderingMode.Glx, X11RenderingMode.Egl],
                    GlProfiles =
                    [
                        new(GlProfileType.OpenGL, 4, 0),
                        new(GlProfileType.OpenGL, 3, 3),
                        new(GlProfileType.OpenGLES, 3, 0),
                    ],
                }
            )
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        Styles.Add(
            new Style(s => s.OfType<FlyoutPresenter>().Class("atlas-menu"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, Theme.Panel),
                    new Setter(TemplatedControl.BorderBrushProperty, Theme.Edge),
                    new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                    new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(10)),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(10)),
                },
            }
        );
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = createWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
