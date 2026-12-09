namespace Refan.Core.Engine;

public enum WatchdogAction { None, Reinitialize, GiveUp, Recovered }

/// <summary>
/// Erkennt eine „tote“ Hardware-Anbindung kurz nach dem Start: Direkt nach dem Booten bekommt
/// LibreHardwareMonitor manchmal keinen funktionierenden Zugriff auf den Mainboard-Chip und liest
/// dauerhaft 0 RPM, obwohl die Lüfter laufen. Ein Neustart von ReFan behebt das; diese Klasse
/// entscheidet, wann die Engine die Hardware stattdessen selbst neu initialisiert.
/// Nicht angeschlossene Anschlüsse melden immer 0 RPM; deshalb zählt eine Hardware nur als
/// gestört, wenn <b>alle</b> ihre Lüfter 0 melden. Dreht auch nur einer (z. B. der CPU-Lüfter), nie.
/// </summary>
public sealed class ZeroRpmWatchdog
{
    /// <summary>
    /// Wartezeit vor jedem Versuch: die erste ab Beginn der 0-RPM-Phase, jede weitere ab dem
    /// vorigen Versuch. Standard: nach 15, 30, 60, 120 und zuletzt 300 Sekunden.
    /// </summary>
    public IReadOnlyList<TimeSpan> Schedule { get; init; } =
        [TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60),
         TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(300)];

    /// <summary>So lange nach dem letzten Versuch noch abwarten, bevor der Nutzer einen Hinweis bekommt.</summary>
    public TimeSpan GiveUpAfter { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Eine neue 0-RPM-Phase wird nur so lange nach dem Start beachtet; später ist 0 RPM eher echt.</summary>
    public TimeSpan ActivePeriod { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Ab diesem Ansteuerwert muss ein Lüfter drehen (darunter stoppen manche absichtlich).</summary>
    public float MinPercent { get; init; } = 20;

    public int Attempts { get; private set; }
    public int MaxAttempts => Schedule.Count;

    private readonly Dictionary<string, DateTime> _since = [];
    private readonly HashSet<string> _gaveUp = [];

    /// <summary>
    /// Prüft den aktuellen Zustand und liefert, was zu tun ist, samt betroffener Hardware.
    /// Berücksichtigt nur Steuerungen mit RPM-Sensor und mindestens <see cref="MinPercent"/>.
    /// </summary>
    public (WatchdogAction Action, string? Hardware) Check(
        IEnumerable<(string Hardware, float? Percent, float? Rpm)> controls, TimeSpan sinceStart, DateTime now)
    {
        var seen = new HashSet<string>();
        (WatchdogAction, string?) result = (WatchdogAction.None, null);

        foreach (var group in controls.Where(c => c.Rpm is not null && c.Percent >= MinPercent).GroupBy(c => c.Hardware))
        {
            string hw = group.Key;
            seen.Add(hw);

            if (!group.All(c => c.Rpm <= 0))
            {
                _since.Remove(hw);
                if (_gaveUp.Remove(hw)) result = (WatchdogAction.Recovered, hw);
                continue;
            }
            if (_gaveUp.Contains(hw) || result.Item1 != WatchdogAction.None) continue;

            if (!_since.TryGetValue(hw, out var since))
            {
                // Neue 0-RPM-Phase: nur kurz nach dem Start, eine laufende Phase wird zu Ende geführt.
                if (sinceStart <= ActivePeriod) _since[hw] = now;
                continue;
            }

            var wait = Attempts < Schedule.Count ? Schedule[Attempts] : GiveUpAfter;
            if (now - since < wait) continue;

            if (Attempts < Schedule.Count)
            {
                Attempts++;
                _since[hw] = now; // nächste Wartezeit ab diesem Versuch
                result = (WatchdogAction.Reinitialize, hw);
            }
            else
            {
                _since.Remove(hw);
                _gaveUp.Add(hw);
                result = (WatchdogAction.GiveUp, hw);
            }
        }

        foreach (var key in _since.Keys.Where(k => !seen.Contains(k)).ToList()) _since.Remove(key);
        return result;
    }
}
