namespace Refan.Core.Config;

/// <summary>Einstellungen einer Steuerung innerhalb eines Profils.</summary>
public sealed class ControlSettings
{
    public bool Enabled { get; set; }
    public string? CurveId { get; set; }
    public float ManualPercent { get; set; } = 50;
    public float MinPercent { get; set; }
    public float Offset { get; set; }
}

/// <summary>Ein Profil ist eine benannte Momentaufnahme aller Steuerungen (z. B. Leise/Normal/Max).</summary>
public sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Profil";
    /// <summary>Hardware-Id der Steuerung → Einstellungen.</summary>
    public Dictionary<string, ControlSettings> Controls { get; set; } = [];
}

public static class ProfileLogic
{
    /// <summary>Aktuellen Zustand der Steuerungen in das Profil schreiben.</summary>
    public static void Capture(Profile profile, IEnumerable<ControlConfig> controls)
    {
        var map = new Dictionary<string, ControlSettings>();
        foreach (var c in controls)
        {
            map[c.HardwareId] = new ControlSettings
            {
                Enabled = c.Enabled,
                CurveId = c.CurveId,
                ManualPercent = c.ManualPercent,
                MinPercent = c.MinPercent,
                Offset = c.Offset,
            };
        }
        profile.Controls = map; // Referenztausch, damit der Engine-Thread nie eine halbe Map sieht
    }

    /// <summary>
    /// Profil auf die Steuerungen anwenden. Steuerungen, die das Profil nicht kennt
    /// (z. B. später hinzugekommene Hardware), bleiben unverändert. Verweist das Profil
    /// auf eine gelöschte Kurve, läuft der Lüfter sicherheitshalber manuell mit 100 %.
    /// </summary>
    public static void Apply(Profile profile, IEnumerable<ControlConfig> controls, ISet<string> existingCurveIds)
    {
        foreach (var c in controls)
        {
            if (!profile.Controls.TryGetValue(c.HardwareId, out var s)) continue;
            c.Enabled = s.Enabled;
            c.MinPercent = s.MinPercent;
            c.Offset = s.Offset;
            if (s.CurveId is not null && !existingCurveIds.Contains(s.CurveId))
            {
                c.CurveId = null;
                c.ManualPercent = 100;
            }
            else
            {
                c.CurveId = s.CurveId;
                c.ManualPercent = s.ManualPercent;
            }
        }
    }

    /// <summary>Legt Leise/Normal/Max an, falls noch keine Profile existieren. „Normal“ ist der aktuelle Zustand.</summary>
    public static void EnsureDefaults(AppConfig config)
    {
        if (config.Profiles.Count > 0) return;

        var normal = new Profile { Name = "Normal" };
        Capture(normal, config.Controls);

        var quiet = new Profile { Name = "Leise" };
        Capture(quiet, config.Controls);
        foreach (var s in quiet.Controls.Values)
        {
            if (s.CurveId is not null) s.Offset = Math.Max(-50, s.Offset - 15);
            else s.ManualPercent = Math.Max(20, s.ManualPercent - 20);
        }

        var max = new Profile { Name = "Max" };
        foreach (var c in config.Controls)
            max.Controls[c.HardwareId] = new ControlSettings { Enabled = true, ManualPercent = 100, MinPercent = c.MinPercent };

        config.Profiles.AddRange([quiet, normal, max]);
        config.ActiveProfileId = normal.Id;
    }
}
