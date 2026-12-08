using System.Windows;
using System.Windows.Controls;
using Refan.App.ViewModels;
using Refan.Core.Curves;

namespace Refan.App.Views;

/// <summary>
/// Bearbeitet die Kurve live; „Verwerfen“ stellt den Zustand beim Öffnen wieder her.
/// </summary>
public partial class CurveEditorWindow : Window
{
    private readonly GraphCurveViewModel _vm;
    private readonly CurvePoint[] _points;
    private readonly float _hysteresis, _responseTime;
    private readonly SensorViewModel? _sensor;
    private readonly string _name;
    private bool _committed;

    public CurveEditorWindow(GraphCurveViewModel vm)
    {
        InitializeComponent();
        Icon = Refan.App.Services.Logo.Image;
        DataContext = _vm = vm;
        _points = [.. vm.Points];
        _hysteresis = vm.Hysteresis;
        _responseTime = vm.ResponseTime;
        _sensor = vm.SelectedSensor;
        _name = vm.Name;
        Title = $"Kurve bearbeiten – {vm.Name}";
    }

    private void ApplyPreset(object sender, RoutedEventArgs e)
    {
        _vm.Points = ((Button)sender).Tag switch
        {
            "silent" => [new(30, 20), new(55, 30), new(70, 55), new(85, 100)],
            "balanced" => [new(30, 30), new(50, 40), new(70, 75), new(80, 100)],
            "performance" => [new(30, 45), new(50, 60), new(65, 85), new(75, 100)],
            "water" => [new(28, 25), new(32, 35), new(38, 70), new(42, 100)],
            _ => _vm.Points,
        };
    }

    private void Done(object sender, RoutedEventArgs e)
    {
        _committed = true;
        Close();
    }

    private void Cancel(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_committed) return;
        _vm.Points = _points;
        _vm.Hysteresis = _hysteresis;
        _vm.ResponseTime = _responseTime;
        _vm.Name = _name;
        if (_sensor is not null) _vm.SelectedSensor = _sensor;
    }
}
