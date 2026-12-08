using System.Collections.ObjectModel;
using System.Globalization;
using Refan.App.Mvvm;
using Refan.Core.Curves;
using Refan.Core.Engine;

namespace Refan.App.ViewModels;

public abstract class CurveViewModel : ObservableObject
{
    private string _valueText = "—";
    private float? _value;

    protected CurveViewModel(Curve curve, MainViewModel main)
    {
        Model = curve;
        Main = main;
        DeleteCommand = new RelayCommand(() => main.DeleteCurve(this));
    }

    public Curve Model { get; }
    protected MainViewModel Main { get; }
    public string Id => Model.Id;
    public abstract string KindName { get; }

    public string Name
    {
        get => Model.Name;
        set
        {
            Model.Name = string.IsNullOrWhiteSpace(value) ? "Kurve" : value.Trim();
            OnPropertyChanged();
            Main.MarkDirty();
        }
    }

    public float? Value { get => _value; private set => Set(ref _value, value); }
    public string ValueText { get => _valueText; private set => Set(ref _valueText, value); }

    public RelayCommand DeleteCommand { get; }

    public virtual void Update(EngineSnapshot snap)
    {
        Value = snap.Curves.GetValueOrDefault(Id);
        ValueText = Value is null ? "—" : $"{Value.Value.ToString("0.#", CultureInfo.CurrentCulture)} %";
    }
}

public sealed class GraphCurveViewModel : CurveViewModel
{
    private readonly GraphCurve _curve;
    private float? _temperature;

    public GraphCurveViewModel(GraphCurve curve, MainViewModel main) : base(curve, main)
    {
        _curve = curve;
        EditCommand = new RelayCommand(() => main.EditCurve(this));
    }

    public override string KindName => "Graph";
    public GraphCurve Curve => _curve;
    public ObservableCollection<SensorViewModel> Sensors => Main.TemperatureSensors;

    public SensorViewModel? SelectedSensor
    {
        get => Main.TemperatureSensors.FirstOrDefault(s => s.Id == _curve.SensorId);
        set
        {
            if (value is null) return;
            _curve.SensorId = value.Id;
            OnPropertyChanged();
            Main.Changed();
            Main.RebuildKeyCurves();
        }
    }

    public IReadOnlyList<CurvePoint> Points
    {
        get => _curve.Points;
        set
        {
            _curve.Points = [.. value.OrderBy(p => p.Temperature)];
            OnPropertyChanged();
            Main.Changed();
        }
    }

    public float Hysteresis
    {
        get => _curve.Hysteresis;
        set { _curve.Hysteresis = Math.Clamp(value, 0, 20); OnPropertyChanged(); Main.Changed(); }
    }

    public float ResponseTime
    {
        get => _curve.ResponseTime;
        set { _curve.ResponseTime = Math.Clamp(value, 0, 120); OnPropertyChanged(); Main.Changed(); }
    }

    /// <summary>Aktuelle Temperatur der Quelle, für den Punkt in der Grafik.</summary>
    public float? Temperature
    {
        get => _temperature;
        private set { if (Set(ref _temperature, value)) OnPropertyChanged(nameof(TemperatureText)); }
    }

    public string TemperatureText => _temperature is { } t
        ? $"{t.ToString("0.#", CultureInfo.CurrentCulture)} °C"
        : "—";

    public RelayCommand EditCommand { get; }

    public void RefreshSensor() => OnPropertyChanged(nameof(SelectedSensor));

    public override void Update(EngineSnapshot snap)
    {
        base.Update(snap);
        Temperature = snap.CurveInputs.GetValueOrDefault(Id);
    }
}

public sealed class FlatCurveViewModel : CurveViewModel
{
    private readonly FlatCurve _curve;

    public FlatCurveViewModel(FlatCurve curve, MainViewModel main) : base(curve, main)
    {
        _curve = curve;
        IncreaseCommand = new RelayCommand(() => FlatValue += 5);
        DecreaseCommand = new RelayCommand(() => FlatValue -= 5);
    }

    public override string KindName => "Flach";

    public float FlatValue
    {
        get => _curve.Value;
        set { _curve.Value = MathF.Round(Math.Clamp(value, 0, 100)); OnPropertyChanged(); Main.Changed(); }
    }

    public RelayCommand IncreaseCommand { get; }
    public RelayCommand DecreaseCommand { get; }
}

public sealed class MixEntry(CurveViewModel curve, MixCurveViewModel owner) : ObservableObject
{
    public CurveViewModel Curve => curve;

    public bool IsSelected
    {
        get => owner.Mix.CurveIds.Contains(curve.Id);
        set
        {
            owner.Toggle(curve.Id, value);
            OnPropertyChanged();
        }
    }
}

public sealed class MixCurveViewModel : CurveViewModel
{
    public MixCurveViewModel(MixCurve curve, MainViewModel main) : base(curve, main) => Mix = curve;

    public override string KindName => "Mix";
    public MixCurve Mix { get; }
    public ObservableCollection<MixEntry> Entries { get; } = [];

    public static IReadOnlyList<KeyValuePair<MixFunction, string>> Functions { get; } =
    [
        new(MixFunction.Max, "Maximum"),
        new(MixFunction.Min, "Minimum"),
        new(MixFunction.Average, "Durchschnitt"),
        new(MixFunction.Sum, "Summe"),
    ];

    public MixFunction Function
    {
        get => Mix.Function;
        set { Mix.Function = value; OnPropertyChanged(); Main.Changed(); }
    }

    public void Toggle(string id, bool on)
    {
        lock (Main.SyncRoot)
        {
            var ids = new List<string>(Mix.CurveIds);
            if (on && !ids.Contains(id)) ids.Add(id);
            if (!on) ids.Remove(id);
            Mix.CurveIds = ids;
        }
        Main.Changed();
    }

    /// <summary>Auswahlliste nach Hinzufügen/Löschen von Kurven neu aufbauen.</summary>
    public void RebuildEntries(IEnumerable<CurveViewModel> curves)
    {
        Entries.Clear();
        foreach (var c in curves.Where(c => c != this))
            Entries.Add(new MixEntry(c, this));
    }
}
