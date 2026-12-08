using System.Globalization;
using Refan.App.Mvvm;
using Refan.Core.Config;
using Refan.Core.Engine;
using Refan.Core.Hardware;

namespace Refan.App.ViewModels;

/// <summary>Eintrag „Manuell“ in der Kurvenauswahl einer Steuerung.</summary>
public sealed class ManualChoice
{
    public static ManualChoice Instance { get; } = new();
    public string Name => "Manuell";
}

public sealed class ControlViewModel : ObservableObject
{
    private readonly ControlConfig _cfg;
    private readonly HwControl _hw;
    private readonly MainViewModel _main;
    private string _percentText = "—", _rpmText = "";
    private bool _failsafe, _isExpanded;
    private double _percentValue;

    public ControlViewModel(ControlConfig cfg, HwControl hw, MainViewModel main)
    {
        _cfg = cfg;
        _hw = hw;
        _main = main;
        ResetNameCommand = new RelayCommand(() => Name = "");
        ToggleHiddenCommand = new RelayCommand(() => { Hidden = !Hidden; });
    }

    public string HardwareId => _cfg.HardwareId;
    public string HardwareLabel => $"{_hw.Name} · {_hw.HardwareName}";
    public IEnumerable<object> Choices => _main.CurveChoices;

    public string Name
    {
        get => _cfg.Name ?? _hw.Name;
        set
        {
            _cfg.Name = string.IsNullOrWhiteSpace(value) || value == _hw.Name ? null : value.Trim();
            OnPropertyChanged();
            _main.MarkDirty();
        }
    }

    public bool Enabled
    {
        get => _cfg.Enabled;
        set { _cfg.Enabled = value; OnPropertyChanged(); _main.Changed(); }
    }

    public bool Hidden
    {
        get => _cfg.Hidden;
        set { _cfg.Hidden = value; OnPropertyChanged(); _main.Changed(); _main.RefreshControlsView(); }
    }

    public object SelectedChoice
    {
        get => _cfg.CurveId is null
            ? ManualChoice.Instance
            : (object?)_main.Curves.FirstOrDefault(c => c.Id == _cfg.CurveId) ?? ManualChoice.Instance;
        set
        {
            // null kommt von der ComboBox beim Neuaufbau der Liste – ignorieren.
            if (value is null) return;
            _cfg.CurveId = (value as CurveViewModel)?.Id;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsManual));
            _main.Changed();
        }
    }

    public bool IsManual => _cfg.CurveId is null;

    public float ManualPercent
    {
        get => _cfg.ManualPercent;
        set { _cfg.ManualPercent = MathF.Round(Math.Clamp(value, 0, 100)); OnPropertyChanged(); _main.Changed(); }
    }

    public float MinPercent
    {
        get => _cfg.MinPercent;
        set { _cfg.MinPercent = Math.Clamp(value, 0, 100); OnPropertyChanged(); _main.Changed(); }
    }

    public float Offset
    {
        get => _cfg.Offset;
        set { _cfg.Offset = Math.Clamp(value, -100, 100); OnPropertyChanged(); _main.Changed(); }
    }

    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public string PercentText { get => _percentText; private set => Set(ref _percentText, value); }
    public string RpmText { get => _rpmText; private set => Set(ref _rpmText, value); }
    public bool Failsafe { get => _failsafe; private set => Set(ref _failsafe, value); }
    /// <summary>Für die Ringanzeige.</summary>
    public double PercentValue { get => _percentValue; private set => Set(ref _percentValue, value); }
    /// <summary>„1240 RPM“ ohne Einheit für die Ringmitte.</summary>
    public string RpmShort => RpmText.Replace(" RPM", "");

    public RelayCommand ResetNameCommand { get; }
    public RelayCommand ToggleHiddenCommand { get; }

    /// <summary>Kurve wurde neu aufgebaut/umbenannt – Auswahl neu anzeigen.</summary>
    public void RefreshChoice() => OnPropertyChanged(nameof(SelectedChoice));

    /// <summary>Nach dem Anwenden eines Profils alle Werte neu anzeigen.</summary>
    public void RefreshAll() => OnPropertyChanged(string.Empty);

    public void Update(ControlState? state)
    {
        if (state is null) return;
        float? shown = state.Target ?? state.Percent;
        PercentText = shown is null ? "—" : $"{shown.Value.ToString("0", CultureInfo.CurrentCulture)} %";
        PercentValue = shown ?? 0;
        RpmText = state.Rpm is null ? "" : $"{state.Rpm.Value.ToString("0", CultureInfo.CurrentCulture)} RPM";
        OnPropertyChanged(nameof(RpmShort));
        Failsafe = state.Failsafe;
    }
}
