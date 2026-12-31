using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.KernelDriver;
using Microsoft.Win32;

namespace Refan.Core.Hardware;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
/// <summary>Echte Hardware über LibreHardwareMonitorLib.</summary>
public sealed class LhmHardwareProvider : IHardwareProvider
{
    // LHM nimmt sonst seinen eigenen Treiber HAWK; ReFan setzt auf das separat installierte PawnIO.
    // Muss vor dem ersten Computer.Open() feststehen.
    static LhmHardwareProvider() => HardwareDriver.Kind = HardwareDriverKind.PawnIo;

    private Computer _computer = CreateComputer();

    private static Computer CreateComputer() => new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsStorageEnabled = true,
        IsMemoryEnabled = true,
    };

    private readonly UpdateVisitor _visitor = new();
    private List<HwSensor> _sensors = [];
    private List<HwControl> _controls = [];

    public string Name => "LibreHardwareMonitor";
    public IReadOnlyList<HwSensor> Sensors => _sensors;
    public IReadOnlyList<HwControl> Controls => _controls;

    /// <summary>PawnIO ist der Kerneltreiber, den LHM für Mainboard-/CPU-Zugriff braucht.</summary>
    public static bool IsPawnIoInstalled()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(key);
            if (k?.GetValue("DisplayVersion") is string) return true;
            using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k64 = hk.OpenSubKey(key);
            return k64?.GetValue("DisplayVersion") is string;
        }
        catch
        {
            return false;
        }
    }

    public void Open()
    {
        _computer.Open();
        _computer.Accept(_visitor);
        Discover();
    }

    public void Update() => _computer.Accept(_visitor);

    public void Reopen()
    {
        try { _computer.Close(); } catch { /* alte Instanz ist ohnehin unbrauchbar */ }
        _computer = CreateComputer();
        Open();
    }

    private void Discover()
    {
        var sensors = new List<HwSensor>();
        var controls = new List<HwControl>();
        var used = new HashSet<string>();

        // LHM vergibt manchmal dieselbe Kennung doppelt (z. B. RTX 5090: GPU Bus/GPU Memory).
        // Doppelte bekommen ein Suffix, damit Konfiguration und Snapshots eindeutig bleiben.
        string Unique(string id)
        {
            if (used.Add(id)) return id;
            for (int n = 2; ; n++)
                if (used.Add($"{id}#{n}")) return $"{id}#{n}";
        }

        foreach (var hw in Flatten(_computer.Hardware))
        {
            foreach (var s in hw.Sensors)
            {
                var kind = s.SensorType switch
                {
                    SensorType.Temperature => SensorKind.Temperature,
                    SensorType.Fan => SensorKind.Fan,
                    SensorType.Load => SensorKind.Load,
                    _ => SensorKind.Other,
                };
                if (kind is SensorKind.Temperature or SensorKind.Fan or SensorKind.Load)
                    sensors.Add(new LhmSensor(s, kind, Unique(s.Identifier.ToString())));

                if (s.SensorType == SensorType.Control && s.Control is { } control)
                {
                    // Lüfter-RPM gleichen Index auf derselben Hardware zuordnen.
                    var fan = hw.Sensors.FirstOrDefault(f => f.SensorType == SensorType.Fan && f.Index == s.Index);
                    controls.Add(new LhmControl(control, fan, hw.Name, Unique(control.Identifier.ToString())));
                }
            }
        }

        _sensors = sensors;
        _controls = controls;
    }

    private static IEnumerable<IHardware> Flatten(IEnumerable<IHardware> hardware)
    {
        foreach (var hw in hardware)
        {
            yield return hw;
            foreach (var sub in Flatten(hw.SubHardware))
                yield return sub;
        }
    }

    public void Dispose()
    {
        foreach (var c in _controls)
        {
            try { c.SetDefault(); } catch { /* best effort */ }
        }
        _computer.Close();
    }

    private sealed class LhmSensor : HwSensor
    {
        private readonly ISensor _s;

        [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
        public LhmSensor(ISensor s, SensorKind kind, string id)
        {
            _s = s;
            Id = id;
            Name = s.Name;
            HardwareName = s.Hardware.Name;
            Kind = kind;
        }

        public override float? Value => _s.Value;
    }

    private sealed class LhmControl : HwControl
    {
        private readonly IControl _c;
        private readonly ISensor? _fan;

        [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
        public LhmControl(IControl c, ISensor? fan, string hardwareName, string id)
        {
            _c = c;
            _fan = fan;
            Id = id;
            Name = c.Sensor.Name;
            HardwareName = hardwareName;
        }

        public override float? Percent => _c.Sensor.Value;
        public override float? Rpm => _fan?.Value;

        public override void SetPercent(float percent) =>
            _c.SetSoftware(Math.Clamp(percent, _c.MinSoftwareValue, _c.MaxSoftwareValue));

        public override void SetDefault() => _c.SetDefault();
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware) sub.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
