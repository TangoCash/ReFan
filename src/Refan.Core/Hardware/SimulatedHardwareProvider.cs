namespace Refan.Core.Hardware;

/// <summary>
/// Simulierte Hardware zum Ausprobieren ohne Adminrechte (Start mit --simulate).
/// Temperaturen schwanken langsam, Lüfter-RPM folgt dem Stellwert.
/// </summary>
public sealed class SimulatedHardwareProvider : IHardwareProvider
{
    private readonly List<SimSensor> _temps;
    private readonly List<SimControl> _controls;
    private readonly List<HwSensor> _sensors;
    private readonly DateTime _start = DateTime.UtcNow;

    public SimulatedHardwareProvider()
    {
        _temps =
        [
            new SimSensor { Id = "/sim/cpu/temp/0", Name = "CPU Package", HardwareName = "Sim CPU", Kind = SensorKind.Temperature, Base = 48, Amp = 18, Period = 40 },
            new SimSensor { Id = "/sim/gpu/temp/0", Name = "GPU Core", HardwareName = "Sim GPU", Kind = SensorKind.Temperature, Base = 45, Amp = 20, Period = 70 },
            new SimSensor { Id = "/sim/mb/temp/0", Name = "Motherboard", HardwareName = "Sim Mainboard", Kind = SensorKind.Temperature, Base = 34, Amp = 3, Period = 120 },
            new SimSensor { Id = "/sim/mb/temp/1", Name = "Wassersensor", HardwareName = "Sim Mainboard", Kind = SensorKind.Temperature, Base = 32, Amp = 4, Period = 200 },
        ];
        _controls =
        [
            new SimControl(1200) { Id = "/sim/mb/control/0", Name = "Fan Control #1", HardwareName = "Sim Mainboard" },
            new SimControl(1600) { Id = "/sim/mb/control/1", Name = "Fan Control #2", HardwareName = "Sim Mainboard" },
            new SimControl(4800) { Id = "/sim/mb/control/2", Name = "Pump Control", HardwareName = "Sim Mainboard" },
        ];
        _sensors = [.. _temps];
        for (int i = 0; i < _controls.Count; i++)
        {
            var c = _controls[i];
            _sensors.Add(new DelegateSensor(() => c.Rpm)
            {
                Id = $"/sim/mb/fan/{i}", Name = c.Name.Replace(" Control", "").Trim(), HardwareName = c.HardwareName, Kind = SensorKind.Fan,
            });
        }
    }

    public string Name => "Simulation";
    public IReadOnlyList<HwSensor> Sensors => _sensors;
    public IReadOnlyList<HwControl> Controls => _controls;

    public void Open() => Update();

    public void Update()
    {
        double t = (DateTime.UtcNow - _start).TotalSeconds;
        foreach (var s in _temps)
            s.Current = (float)(s.Base + s.Amp * Math.Sin(2 * Math.PI * t / s.Period) + Random.Shared.NextDouble() * 0.6);
        foreach (var c in _controls) c.Tick();
    }

    public void Dispose() { }

    private sealed class SimSensor : HwSensor
    {
        public double Base, Amp, Period;
        public float Current;
        public override float? Value => Current;
    }

    private sealed class DelegateSensor(Func<float?> value) : HwSensor
    {
        public override float? Value => value();
    }

    private sealed class SimControl(float maxRpm) : HwControl
    {
        private float _target = 40, _percent = 40, _rpm;
        private bool _software;

        public override float? Percent => _percent;
        public override float? Rpm => _rpm;
        public override void SetPercent(float percent) { _software = true; _target = Math.Clamp(percent, 0, 100); }
        public override void SetDefault() { _software = false; _target = 40; }

        public void Tick()
        {
            _percent += (_target - _percent) * 0.5f;
            float goal = _percent < 15 ? 0 : maxRpm * (0.2f + 0.8f * _percent / 100f);
            _rpm += (goal - _rpm) * 0.4f + (float)(Random.Shared.NextDouble() - 0.5) * 10;
            _rpm = Math.Max(0, _rpm);
            _ = _software;
        }
    }
}
