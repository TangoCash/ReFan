namespace Refan.Core.Engine;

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
    /// <summary>So lange müssen alle angesteuerten Lüfter einer Hardware 0 RPM melden.</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(15);
    /// <summary>Nur in dieser Zeit nach dem Start prüfen; später ist 0 RPM eher echt.</summary>
    public TimeSpan ActivePeriod { get; init; } = TimeSpan.FromMinutes(5);
    public int MaxAttempts { get; init; } = 3;
    /// <summary>Ab diesem Ansteuerwert muss ein Lüfter drehen (darunter stoppen manche absichtlich).</summary>
    public float MinPercent { get; init; } = 20;

    public int Attempts { get; private set; }
    private readonly Dictionary<string, DateTime> _zeroSince = [];

    /// <summary>
    /// Liefert den Namen der Hardware, die neu initialisiert werden soll, sonst null.
    /// Berücksichtigt nur Steuerungen mit RPM-Sensor und mindestens <see cref="MinPercent"/>.
    /// </summary>
    public string? Check(IEnumerable<(string Hardware, float? Percent, float? Rpm)> controls, TimeSpan sinceStart, DateTime now)
    {
        if (Attempts >= MaxAttempts || sinceStart > ActivePeriod)
        {
            _zeroSince.Clear();
            return null;
        }

        var seen = new HashSet<string>();
        foreach (var group in controls.Where(c => c.Rpm is not null && c.Percent >= MinPercent).GroupBy(c => c.Hardware))
        {
            seen.Add(group.Key);
            if (!group.All(c => c.Rpm <= 0))
            {
                _zeroSince.Remove(group.Key);
                continue;
            }
            if (!_zeroSince.TryGetValue(group.Key, out var since))
            {
                _zeroSince[group.Key] = now;
                continue;
            }
            if (now - since >= Window)
            {
                Attempts++;
                _zeroSince.Clear();
                return group.Key;
            }
        }
        foreach (var key in _zeroSince.Keys.Where(k => !seen.Contains(k)).ToList()) _zeroSince.Remove(key);
        return null;
    }
}
