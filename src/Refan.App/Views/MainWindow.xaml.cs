using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Refan.App.Services;
using Refan.App.ViewModels;
using Refan.Core.Config;

namespace Refan.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly App _app;
    private bool _forceClose;

    public MainWindow(MainViewModel vm, App app)
    {
        InitializeComponent();
        _vm = vm;
        _app = app;
        DataContext = vm;
        Icon = Logo.Image;
        LogoImg.Source = Logo.Image;
        if (vm.IsSimulated) Title += " (Simulation)";
        vm.Prompt = (title, value) =>
        {
            var dlg = new InputDialog(title, value) { Owner = IsVisible ? this : null };
            return dlg.ShowDialog() == true ? dlg.Value : null;
        };

        vm.EditCurveRequested = curve => new CurveEditorWindow(curve) { Owner = this }.ShowDialog();
        vm.Confirm = (title, text) =>
            MessageBox.Show(this, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        vm.Inform = (title, text) =>
            MessageBox.Show(this, text, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_forceClose) return;
        e.Cancel = true;
        if (_vm.MinimizeToTray) Hide();
        else _app.ExitApp();
    }

    /// <summary>Öffnet das ContextMenu eines Buttons per Linksklick.</summary>
    private void OpenMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } b)
        {
            menu.PlacementTarget = b;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void RestartAsAdmin(object sender, RoutedEventArgs e) => _app.RestartElevated();

    private void OpenPawnIo(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://pawnio.eu/") { UseShellExecute = true });

    private void OpenConfigFolder(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(ConfigStore.DefaultPath)!;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }
}
