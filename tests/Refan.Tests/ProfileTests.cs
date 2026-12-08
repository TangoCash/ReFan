using Refan.Core.Config;

namespace Refan.Tests;

public class ProfileTests
{
    private static AppConfig Config()
    {
        var cfg = new AppConfig();
        cfg.Controls.Add(new ControlConfig { HardwareId = "a", Enabled = true, CurveId = "c1", Offset = 0 });
        cfg.Controls.Add(new ControlConfig { HardwareId = "b", Enabled = true, ManualPercent = 60 });
        return cfg;
    }

    [Fact]
    public void Defaults_create_quiet_normal_max_and_activate_normal()
    {
        var cfg = Config();
        ProfileLogic.EnsureDefaults(cfg);
        Assert.Equal(["Leise", "Normal", "Max"], cfg.Profiles.Select(p => p.Name));
        Assert.Equal(cfg.Profiles[1].Id, cfg.ActiveProfileId);
        Assert.Equal(-15, cfg.Profiles[0].Controls["a"].Offset);
        Assert.Equal(40, cfg.Profiles[0].Controls["b"].ManualPercent);
        Assert.All(cfg.Profiles[2].Controls.Values, s => Assert.Equal(100, s.ManualPercent));
        Assert.All(cfg.Profiles[2].Controls.Values, s => Assert.Null(s.CurveId));
    }

    [Fact]
    public void Defaults_do_not_overwrite_existing_profiles()
    {
        var cfg = Config();
        cfg.Profiles.Add(new Profile { Name = "Eigenes" });
        ProfileLogic.EnsureDefaults(cfg);
        Assert.Single(cfg.Profiles);
    }

    [Fact]
    public void Apply_restores_captured_state_and_ignores_unknown_controls()
    {
        var cfg = Config();
        var p = new Profile();
        ProfileLogic.Capture(p, cfg.Controls);
        cfg.Controls[1].ManualPercent = 10;
        cfg.Controls.Add(new ControlConfig { HardwareId = "new", ManualPercent = 33 });

        ProfileLogic.Apply(p, cfg.Controls, new HashSet<string> { "c1" });

        Assert.Equal(60, cfg.Controls[1].ManualPercent);
        Assert.Equal("c1", cfg.Controls[0].CurveId);
        Assert.Equal(33, cfg.Controls[2].ManualPercent);
    }

    [Fact]
    public void Apply_with_deleted_curve_falls_back_to_full_speed()
    {
        var cfg = Config();
        var p = new Profile();
        ProfileLogic.Capture(p, cfg.Controls);
        ProfileLogic.Apply(p, cfg.Controls, new HashSet<string>());
        Assert.Null(cfg.Controls[0].CurveId);
        Assert.Equal(100, cfg.Controls[0].ManualPercent);
    }
}
