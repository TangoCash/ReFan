using System.Globalization;
using Refan.App.Mvvm;
using Refan.Core.Hardware;

namespace Refan.App.ViewModels;

public sealed class SensorViewModel(HwSensor sensor, MainViewModel main) : ObservableObject
{
    private float? _value, _min, _max;

    public string Id => sensor.Id;
    public SensorKind Kind => sensor.Kind;
    public string HardwareName => sensor.HardwareName;
    public string OriginalName => sensor.Name;

    public string Name
    {
        get => main.Config.SensorNames.TryGetValue(Id, out var n) ? n : sensor.Name;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == sensor.Name) main.Config.SensorNames.Remove(Id);
            else main.Config.SensorNames[Id] = value.Trim();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            main.MarkDirty();
        }
    }

    public float? Value => _value;
    public string ValueText => Format(_value);
    public string MinMaxText => $"{Format(_min)} / {Format(_max)}";
    /// <summary>Text für Auswahllisten, z. B. "34 °C - CPU Package - Ryzen 7".</summary>
    public string Display => $"{Format(_value)} - {Name} - {HardwareName}";

    private string Format(float? v) => v is null
        ? "—"
        : Kind == SensorKind.Fan
            ? $"{v.Value.ToString("0", CultureInfo.CurrentCulture)} {sensor.Unit}"
            : $"{v.Value.ToString("0.#", CultureInfo.CurrentCulture)} {sensor.Unit}";

    public void Update(float? value)
    {
        if (_value == value) return;
        _value = value;
        if (value is { } v)
        {
            _min = _min is null ? v : Math.Min(_min.Value, v);
            _max = _max is null ? v : Math.Max(_max.Value, v);
        }
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(MinMaxText));
        OnPropertyChanged(nameof(Display));
    }
}

public sealed class SensorSectionViewModel(string title, IReadOnlyList<SensorViewModel> sensors, bool expanded) : ObservableObject
{
    private bool _isExpanded = expanded;
    public string Title => title;
    public string Header => $"{title} ({sensors.Count})";
    public IReadOnlyList<SensorViewModel> Sensors => sensors;
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
}

/// <summary>Alle Sensoren einer Hardware, gegliedert nach Art.</summary>
public sealed class SensorGroupViewModel(string hardwareName, IReadOnlyList<SensorSectionViewModel> sections)
{
    public string HardwareName => hardwareName;
    public IReadOnlyList<SensorSectionViewModel> Sections => sections;

    public static SensorGroupViewModel Create(string hardwareName, IEnumerable<SensorViewModel> sensors)
    {
        var sections = sensors
            .GroupBy(s => s.Kind)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var list = g.OrderBy(s => s.OriginalName, NaturalComparer.Instance).ToList();
                // Lange Listen (z. B. 32 Threads Auslastung) eingeklappt starten.
                bool expanded = g.Key != SensorKind.Load && list.Count <= 12;
                return new SensorSectionViewModel(Title(g.Key), list, expanded);
            })
            .ToList();
        return new SensorGroupViewModel(hardwareName, sections);
    }

    private static string Title(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => "Temperaturen",
        SensorKind.Fan => "Lüfter",
        SensorKind.Load => "Auslastung",
        _ => "Sonstige",
    };
}

/// <summary>Sortiert „Core #2“ vor „Core #10“ wie der Explorer.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static NaturalComparer Instance { get; } = new();

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string a, string b);

    public int Compare(string? x, string? y) => StrCmpLogicalW(x ?? "", y ?? "");
}
