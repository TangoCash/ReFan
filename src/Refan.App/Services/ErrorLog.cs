using System.IO;
using Refan.Core.Config;

namespace Refan.App.Services;

public static class ErrorLog
{
    public static string PathName { get; } = Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "error.log");

    public static void Write(string context, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.AppendAllText(PathName, $"[{DateTime.Now:s}] {context}: {ex}\n\n");
        }
        catch { /* Logging darf nie selbst Fehler werfen */ }
    }
}
