using Refan.Core.Engine;
using Xunit;

namespace Refan.Tests;

public class WatchdogTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Early = TimeSpan.FromSeconds(30);

    private static (string, float?, float?)[] Board(float rpm1, float rpm2) =>
        [("Nuvoton", 45f, rpm1), ("Nuvoton", 30f, rpm2)];

    [Fact]
    public void TriggersWhenAllFansOfHardwareStayAtZero()
    {
        var w = new ZeroRpmWatchdog();
        Assert.Null(w.Check(Board(0, 0), Early, T0));
        Assert.Null(w.Check(Board(0, 0), Early, T0.AddSeconds(10)));
        Assert.Equal("Nuvoton", w.Check(Board(0, 0), Early, T0.AddSeconds(15)));
        Assert.Equal(1, w.Attempts);
    }

    [Fact]
    public void OneSpinningFanOrLowDutyPreventsTrigger()
    {
        var w = new ZeroRpmWatchdog();
        w.Check(Board(0, 900), Early, T0);
        Assert.Null(w.Check(Board(0, 900), Early, T0.AddSeconds(30)));

        // Unter 20 % dürfen Lüfter stehen (z. B. Zero-RPM-Modus).
        (string, float?, float?)[] idle = [("GPU", 0f, 0f), ("GPU", 10f, 0f)];
        w.Check(idle, Early, T0);
        Assert.Null(w.Check(idle, Early, T0.AddSeconds(30)));
    }

    [Fact]
    public void UnpluggedHeadersDoNotTriggerWhileAnyFanSpins()
    {
        // Wie NCT6701D: nur CPU Fan und Chassis Fan #2 angeschlossen, der Rest meldet 0 RPM.
        (string, float?, float?)[] board =
        [
            ("Nuvoton NCT6701D", 60f, 0f),    // AIO Pump (leer)
            ("Nuvoton NCT6701D", 40f, 0f),    // Chassis #1 (leer)
            ("Nuvoton NCT6701D", 30f, 464f),  // Chassis #2
            ("Nuvoton NCT6701D", 40f, 0f),    // Chassis #3 (leer)
            ("Nuvoton NCT6701D", 45f, 2192f), // CPU Fan
        ];
        var w = new ZeroRpmWatchdog();
        for (int s = 0; s <= 120; s += 5)
            Assert.Null(w.Check(board, Early, T0.AddSeconds(s)));
        Assert.Equal(0, w.Attempts);
    }

    [Fact]
    public void RecoveryResetsTimerAndLimitsApply()
    {
        var w = new ZeroRpmWatchdog { MaxAttempts = 1 };
        w.Check(Board(0, 0), Early, T0);
        w.Check(Board(800, 700), Early, T0.AddSeconds(10)); // erholt
        Assert.Null(w.Check(Board(0, 0), Early, T0.AddSeconds(16)));
        Assert.NotNull(w.Check(Board(0, 0), Early, T0.AddSeconds(31)));
        // Versuche aufgebraucht
        w.Check(Board(0, 0), Early, T0.AddSeconds(40));
        Assert.Null(w.Check(Board(0, 0), Early, T0.AddSeconds(60)));
        // Nach der Startphase nie
        var late = new ZeroRpmWatchdog();
        late.Check(Board(0, 0), TimeSpan.FromMinutes(6), T0);
        Assert.Null(late.Check(Board(0, 0), TimeSpan.FromMinutes(6), T0.AddSeconds(30)));
    }
}
