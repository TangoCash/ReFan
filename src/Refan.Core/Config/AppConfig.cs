using System.Text.Json;
using System.Text.Json.Serialization;
using Refan.Core.Curves;

namespace Refan.Core.Config;

public sealed class AppConfig
{
    /// <summary>False beim allerersten Start: dann wird eine Beispielkurve angelegt.</summary>
    public bool Initialized { get; set; }
    public int UpdateIntervalMs { get; set; } = 1000;
    public bool MinimizeToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    /// <summary>Beim Start und alle 12 Stunden auf GitHub nach einer neueren Version suchen.</summary>
    public bool CheckForUpdates { get; set; } = true;
    public List<Curve> Curves { get; set; } = [];
    public List<ControlConfig> Controls { get; set; } = [];
    public List<Profile> Profiles { get; set; } = [];
    /// <summary>Änderungen an Steuerungen werden automatisch in dieses Profil übernommen.</summary>
    public string? ActiveProfileId { get; set; }
    /// <summary>Vom Nutzer vergebene Sensornamen (Sensor-Id → Name).</summary>
    public Dictionary<string, string> SensorNames { get; set; } = [];
}

public sealed class ControlConfig
{
    /// <summary>Hardware-Id der Steuerung.</summary>
    public required string HardwareId { get; set; }
    public string? Name { get; set; }
    /// <summary>Wenn false, steuert BIOS/Firmware den Lüfter.</summary>
    public bool Enabled { get; set; }
    /// <summary>null = manueller Wert.</summary>
    public string? CurveId { get; set; }
    public float ManualPercent { get; set; } = 50;
    /// <summary>Werte unterhalb werden auf dieses Minimum angehoben.</summary>
    public float MinPercent { get; set; }
    /// <summary>Wird auf den Kurvenwert addiert.</summary>
    public float Offset { get; set; }
    public bool Hidden { get; set; }
}

public static class ConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Refan", "config.json");

    public static AppConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), JsonOptions) ?? new AppConfig();
        }
        catch (Exception)
        {
            // Defekte Datei sichern statt sie stillschweigend zu überschreiben.
            try { File.Copy(path, path + ".broken", overwrite: true); } catch { }
        }
        return new AppConfig();
    }

    public static void Save(AppConfig config, string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }
}
