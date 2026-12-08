using Refan.Core.Config;
using Refan.Core.Curves;
using Refan.Core.Engine;
using Refan.Core.Hardware;

namespace Refan.Tests;

public class CurveTests
{
    private static readonly List<CurvePoint> Pts = [new(30, 20), new(60, 50), new(80, 100)];

    [Theory]
    [InlineData(10, 20)]
    [InlineData(30, 20)]
    [InlineData(45, 35)]
    [InlineData(70, 75)]
    [InlineData(95, 100)]
    public void Interpolates_and_clamps(float t, float expected) =>
        Assert.Equal(expected, GraphCurve.Interpolate(Pts, t), 3);

    [Fact]
    public void Interpolate_ignores_point_order() =>
        Assert.Equal(35, GraphCurve.Interpolate([new(60, 50), new(30, 20)], 45), 3);

    [Fact]
    public void Hysteresis_holds_value_for_small_changes()
    {
        var c = new GraphCurve { SensorId = "s", Points = Pts, Hysteresis = 2, ResponseTime = 0 };
        var ctx = new Ctx { ["s"] = 45 };
        Assert.Equal(35, c.Compute(ctx)!.Value, 3);
        ctx["s"] = 46;
        Assert.Equal(35, c.Compute(ctx)!.Value, 3);
        ctx["s"] = 47;
        Assert.Equal(37, c.Compute(ctx)!.Value, 3);
    }

    [Fact]
    public void Missing_sensor_returns_null()
    {
        var c = new GraphCurve { SensorId = "missing" };
        Assert.Null(c.Compute(new Ctx()));
    }

    [Fact]
    public void Smoothing_moves_toward_target()
    {
        var c = new GraphCurve { SensorId = "s", Points = Pts, Hysteresis = 0, ResponseTime = 5 };
        var ctx = new Ctx { ["s"] = 45 };
        c.Compute(ctx); // 35
        ctx["s"] = 30; // Ziel 20
        float v = c.Compute(ctx)!.Value;
        Assert.InRange(v, 20.01f, 34.99f);
    }

    [Fact]
    public void Config_roundtrips_polymorphic_curves()
    {
        var cfg = new AppConfig();
        cfg.Curves.Add(new GraphCurve { Name = "GPU", SensorId = "x" });
        cfg.Curves.Add(new FlatCurve { Value = 70 });
        cfg.Curves.Add(new MixCurve { CurveIds = ["a"], Function = MixFunction.Average });
        var path = Path.Combine(Path.GetTempPath(), $"refan-{Guid.NewGuid():N}.json");
        try
        {
            ConfigStore.Save(cfg, path);
            var back = ConfigStore.Load(path);
            Assert.IsType<GraphCurve>(back.Curves[0]);
            Assert.Equal(70, Assert.IsType<FlatCurve>(back.Curves[1]).Value);
            Assert.Equal(MixFunction.Average, Assert.IsType<MixCurve>(back.Curves[2]).Function);
        }
        finally { File.Delete(path); }
    }

    private sealed class Ctx : Dictionary<string, float?>, ICurveContext
    {
        public float? GetSensorValue(string id) => TryGetValue(id, out var v) ? v : null;
        public float? GetCurveValue(string id) => null;
        public double DeltaSeconds => 1;
    }
}

public class EngineTests
{
    [Fact]
    public void Applies_curve_offset_min_and_failsafe()
    {
        var hw = new FakeHw();
        var cfg = new AppConfig();
        var curve = new GraphCurve { Id = "c", SensorId = "t", Points = [new(0, 0), new(100, 100)], Hysteresis = 0, ResponseTime = 0 };
        cfg.Curves.Add(curve);
        cfg.Controls.Add(new ControlConfig { HardwareId = "f1", Enabled = true, CurveId = "c", Offset = 5, MinPercent = 0 });
        cfg.Controls.Add(new ControlConfig { HardwareId = "f2", Enabled = true, ManualPercent = 10, MinPercent = 25 });
        using var engine = new FanEngine(hw, cfg);

        hw.Temp = 40;
        engine.Tick(1);
        Assert.Equal(45, hw.Fans[0].Set);
        Assert.Equal(25, hw.Fans[1].Set);

        hw.Temp = null; // Sensor fällt aus
        engine.Tick(1);
        Assert.Equal(100, hw.Fans[0].Set);
        Assert.True(engine.Snapshot!.Controls["f1"].Failsafe);
    }

    [Fact]
    public void Disabling_returns_control_to_default()
    {
        var hw = new FakeHw();
        var cfg = new AppConfig();
        cfg.Controls.Add(new ControlConfig { HardwareId = "f1", Enabled = true, ManualPercent = 60 });
        using var engine = new FanEngine(hw, cfg);
        engine.Tick(1);
        Assert.Equal(60, hw.Fans[0].Set);
        cfg.Controls[0].Enabled = false;
        engine.Tick(1);
        Assert.Null(hw.Fans[0].Set);
    }

    [Fact]
    public void Mix_cycle_does_not_hang_and_triggers_failsafe()
    {
        var hw = new FakeHw();
        var cfg = new AppConfig();
        cfg.Curves.Add(new MixCurve { Id = "a", CurveIds = ["b"] });
        cfg.Curves.Add(new MixCurve { Id = "b", CurveIds = ["a"] });
        cfg.Controls.Add(new ControlConfig { HardwareId = "f1", Enabled = true, CurveId = "a" });
        using var engine = new FanEngine(hw, cfg);
        engine.Tick(1);
        Assert.Equal(100, hw.Fans[0].Set);
    }

    private sealed class FakeHw : IHardwareProvider
    {
        public float? Temp = 40;
        public readonly List<FakeFan> Fans = [new() { Id = "f1", Name = "F1", HardwareName = "HW" }, new() { Id = "f2", Name = "F2", HardwareName = "HW" }];
        public string Name => "Fake";
        public IReadOnlyList<HwSensor> Sensors => [new FakeSensor(this) { Id = "t", Name = "T", HardwareName = "HW", Kind = SensorKind.Temperature }];
        public IReadOnlyList<HwControl> Controls => Fans;
        public void Open() { }
        public void Update() { }
        public void Dispose() { }
    }

    private sealed class FakeSensor(FakeHw hw) : HwSensor { public override float? Value => hw.Temp; }

    private sealed class FakeFan : HwControl
    {
        public float? Set;
        public override float? Percent => Set;
        public override float? Rpm => Set * 10;
        public override void SetPercent(float p) => Set = p;
        public override void SetDefault() => Set = null;
    }
}
