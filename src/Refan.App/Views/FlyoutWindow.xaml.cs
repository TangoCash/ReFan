using System.Windows;
using System.Windows.Media;
using Refan.App.Services;
using Refan.App.ViewModels;

namespace Refan.App.Views;

/// <summary>Kompaktes Fenster über dem Infobereich: wichtigste Werte und Profilwahl.</summary>
public partial class FlyoutWindow : Window
{
    private readonly App _app;
    private DateTime _closedAt;

    public FlyoutWindow(MainViewModel vm, App app)
    {
        InitializeComponent();
        DataContext = vm;
        _app = app;
        Deactivated += (_, _) => HideFlyout();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) HideFlyout(); };
    }

    public ImageSource LogoImage => Logo.Image;

    /// <summary>Ein-/ausblenden. Der Klick aufs Tray-Icon deaktiviert das Flyout erst –
    /// ohne die Zeitsperre würde es sofort wieder aufgehen.</summary>
    public void Toggle()
    {
        if (IsVisible) { HideFlyout(); return; }
        if ((DateTime.UtcNow - _closedAt).TotalMilliseconds < 300) return;

        Show();
        UpdateLayout();
        // Unten rechts über der Taskleiste (Arbeitsbereich in DIPs).
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth;
        Top = area.Bottom - ActualHeight;
        Activate();
    }

    private void HideFlyout()
    {
        if (!IsVisible) return;
        _closedAt = DateTime.UtcNow;
        Hide();
    }

    private void OpenMain(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _app.ShowMainWindow();
    }

    private void ExitApp(object sender, RoutedEventArgs e) => _app.ExitApp();
}
