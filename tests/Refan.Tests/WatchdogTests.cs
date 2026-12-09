using Refan.Core.Engine;
using Xunit;

namespace Refan.Tests;

public class WatchdogTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Early = TimeSpan.FromSeconds(30);

    private static (string, float?, float?)[] Board(float rpm1, float rpm2) =>
        [("Nuvoton", 45f, rpm1), ("Nuvoton", 30f, rpm2)];

    /// <summary>Simuliert dauerhaft 0 RPM in 1-s-Ticks und sammelt die Zeitpunkte der Aktionen.</summary>
    private static List<(int Second, WatchdogAction Action)> RunZero(ZeroRpmWatchdog w, int seconds)
    {
        var events = new List<(int, WatchdogAction)>();
        for (int s = 0; s <= seconds; s++)
        {
            var (a, _) = w.Check(Board(0, 0), TimeSpan.FromSeconds(30 + s), T0.AddSeconds(s));
            if (a != WatchdogAction.None) events.Add((s, a));
        }
        return events;
    }

    [Fact]
    public void FollowsScheduleThenGivesUp()
    {
        var events = RunZero(new ZeroRpmWatchdog(), 700);
        // Versuche nach 15, +30, +60, +120, +300 s; Hinweis 30 s nach dem letzten Versuch.
        Assert.Equal(
            [(15, WatchdogAction.Reinitialize), (45, WatchdogAction.Reinitialize), (105, WatchdogAction.Reinitialize),
             (225, WatchdogAction.Reinitialize), (525, WatchdogAction.Reinitialize), (555, WatchdogAction.GiveUp)],
            events);
    }

    [Fact]
    public void ReportsRecoveryAfterGivingUp()
    {
        var w = new ZeroRpmWatchdog();
        RunZero(w, 600);
        var (a, hw) = w.Check(Board(800, 0), Early, T0.AddSeconds(601));
        Assert.Equal(WatchdogAction.Recovered, a);
        Assert.Equal("Nuvoton", hw);
    }

    [Fact]
    public void StopsWhenFansRecoverMidSchedule()
    {
        var w = new ZeroRpmWatchdog();
        RunZero(w, 50); // zwei Versuche
        Assert.Equal(2, w.Attempts);
        for (int s = 51; s < 400; s++)
            Assert.Equal(WatchdogAction.None, w.Check(Board(900, 0), Early, T0.AddSeconds(s)).Action);
    }

    [Fact]
    public void OneSpinningFanOrLowDutyPreventsTrigger()
    {
        var w = new ZeroRpmWatchdog();
        w.Check(Board(0, 900), Early, T0);
        Assert.Equal(WatchdogAction.None, w.Check(Board(0, 900), Early, T0.AddSeconds(30)).Action);

        // Unter 20 % dürfen Lüfter stehen (z. B. Zero-RPM-Modus).
        (string, float?, float?)[] idle = [("GPU", 0f, 0f), ("GPU", 10f, 0f)];
        w.Check(idle, Early, T0);
        Assert.Equal(WatchdogAction.None, w.Check(idle, Early, T0.AddSeconds(30)).Action);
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
            Assert.Equal(WatchdogAction.None, w.Check(board, Early, T0.AddSeconds(s)).Action);
        Assert.Equal(0, w.Attempts);
    }

    [Fact]
    public void IgnoresNewZeroPhaseAfterStartPeriod()
    {
        var w = new ZeroRpmWatchdog();
        for (int s = 0; s <= 60; s++)
            Assert.Equal(WatchdogAction.None, w.Check(Board(0, 0), TimeSpan.FromMinutes(6), T0.AddSeconds(s)).Action);
    }
}
