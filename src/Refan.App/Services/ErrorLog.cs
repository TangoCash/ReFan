using System.IO;
using Refan.Core.Config;

namespace Refan.App.Services;

public static class ErrorLog
{
    public static string PathName { get; } = Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "error.log");

    public static void Write(string context, Exception ex) => Append($"{context}: {ex}");

    /// <summary>Hinweis ohne Ausnahme, z. B. eine automatische Korrektur.</summary>
    public static void Write(string context, string message) => Append($"{context}: {message}");

    private static void Append(string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.AppendAllText(PathName, $"[{DateTime.Now:s}] {text}\n\n");
        }
        catch { /* Logging darf nie selbst Fehler werfen */ }
    }
}
