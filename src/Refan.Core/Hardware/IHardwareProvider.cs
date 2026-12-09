namespace Refan.Core.Hardware;

/// <summary>Abstraktion über die Hardware. Alle Aufrufe erfolgen vom Engine-Thread aus.</summary>
public interface IHardwareProvider : IDisposable
{
    string Name { get; }
    void Open();
    /// <summary>Liest alle Sensoren neu ein.</summary>
    void Update();
    IReadOnlyList<HwSensor> Sensors { get; }
    IReadOnlyList<HwControl> Controls { get; }

    /// <summary>
    /// Hardwarezugriff komplett neu aufbauen (wie ein Neustart der App). Kennungen bleiben gleich,
    /// die Listen <see cref="Sensors"/> und <see cref="Controls"/> werden ersetzt.
    /// </summary>
    void Reopen() { }
}

public enum SensorKind { Temperature, Fan, Load, Other }

public abstract class HwSensor
{
    /// <summary>Stabiler Bezeichner, wird in der Konfiguration gespeichert.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string HardwareName { get; init; }
    public SensorKind Kind { get; init; }
    public abstract float? Value { get; }

    public string Unit => Kind switch
    {
        SensorKind.Temperature => "°C",
        SensorKind.Fan => "RPM",
        SensorKind.Load => "%",
        _ => "",
    };

    public override string ToString() => $"{Name} - {HardwareName}";
}

public abstract class HwControl
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string HardwareName { get; init; }

    /// <summary>Aktueller Stellwert in Prozent, falls lesbar.</summary>
    public abstract float? Percent { get; }
    /// <summary>Drehzahl des zugehörigen Lüfters, falls zugeordnet.</summary>
    public abstract float? Rpm { get; }
    public abstract void SetPercent(float percent);
    /// <summary>Gibt die Steuerung an BIOS/Firmware zurück.</summary>
    public abstract void SetDefault();
}
