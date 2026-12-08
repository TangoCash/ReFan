using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Refan.App.Services;

namespace Refan.App.Views;

/// <summary>
/// Kurzes Logo in der Bildschirmmitte beim minimierten Start: einblenden, Pfeile drehen sich
/// um „Re“, ausblenden. Durchklickbar, ohne Fokus und ohne Taskleisteneintrag.
/// </summary>
public sealed class SplashWindow : Window
{
    private const double LogoSize = 220;
    private static readonly TimeSpan FadeInEnd = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan SpinTime = TimeSpan.FromMilliseconds(1600);
    private static readonly TimeSpan FadeOutStart = TimeSpan.FromMilliseconds(1900);
    private static readonly TimeSpan End = TimeSpan.FromMilliseconds(2350);

    private readonly RotateTransform _spin = new(0, LogoSize / 2, LogoSize / 2);
    private readonly ScaleTransform _zoom = new(0.8, 0.8);

    public SplashWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Opacity = 0;
        Title = "ReFan";

        var logo = new Grid
        {
            Width = LogoSize,
            Height = LogoSize,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _zoom,
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
        };
        logo.Children.Add(new Image { Source = Logo.DiscLayer });
        logo.Children.Add(new Image { Source = Logo.ArrowsLayer, RenderTransform = _spin });
        logo.Children.Add(new Image { Source = Logo.LettersLayer });

        var name = new TextBlock
        {
            Text = "ReFan",
            FontFamily = new FontFamily("Segoe UI Semibold"),
            FontSize = 30,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8, Color = Colors.Black },
        };

        var panel = new StackPanel { Margin = new Thickness(40) }; // Platz für den Schatten
        panel.Children.Add(logo);
        panel.Children.Add(name);
        Content = panel;

        SourceInitialized += (_, _) => MakeClickThrough();
        Loaded += (_, _) => Animate();
    }

    private void Animate()
    {
        // Einblenden, halten, ausblenden – danach schließt sich das Fenster.
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(FadeInEnd), new CubicEase { EasingMode = EasingMode.EaseOut }));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(FadeOutStart)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(End), new CubicEase { EasingMode = EasingMode.EaseIn }));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);

        var zoomIn = new DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(500)) { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } };
        _zoom.BeginAnimation(ScaleTransform.ScaleXProperty, zoomIn);
        _zoom.BeginAnimation(ScaleTransform.ScaleYProperty, zoomIn);

        // Eineinhalb Umdrehungen: schnell anlaufen, sanft ausrollen; endet wieder in der Logo-Stellung.
        _spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 540, SpinTime)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
