using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace Refan.App.Services;

/// <summary>
/// Autostart mit Adminrechten über die Windows-Aufgabenplanung („Mit höchsten Privilegien ausführen“).
/// Ein Eintrag unter Run würde bei der Anmeldung keine Adminrechte bekommen.
/// Anlegen und Löschen brauchen selbst Adminrechte; ohne sie startet ReFan sich kurz erhöht als Helfer.
/// </summary>
public static class Autostart
{
    public const string TaskName = "ReFan";
    public const string HelperArg = "--set-autostart";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static string ExePath => Environment.ProcessPath!;

    /// <summary>SID der Gruppe „Benutzer“: die Aufgabe läuft für jeden angemeldeten Benutzer in dessen Sitzung.</summary>
    private const string UsersGroupSid = "S-1-5-32-545";

    /// <summary>Gibt es die Aufgabe, und startet sie diese Exe?</summary>
    public static bool IsEnabled() => QueryTask() is { } t && CommandOf(t) is { } cmd && SamePath(cmd, ExePath);

    /// <summary>
    /// Aufgabe existiert, entspricht aber nicht mehr dem aktuellen Stand: andere Exe (verschoben)
    /// oder noch der alte Auslöser nur für einen bestimmten Benutzer.
    /// </summary>
    public static bool NeedsRepair()
    {
        if (QueryTask() is not { } t) return false;
        bool sameExe = CommandOf(t) is { } cmd && SamePath(cmd, ExePath);
        bool anyUser = t.Descendants(Ns + "LogonTrigger").All(e => e.Element(Ns + "UserId") is null);
        bool usersGroup = t.Descendants(Ns + "Principal").Any(e => e.Element(Ns + "GroupId")?.Value == UsersGroupSid);
        return !sameExe || !anyUser || !usersGroup;
    }

    /// <summary>Legt die Aufgabe an oder löscht sie. Braucht Adminrechte.</summary>
    public static void Apply(bool enable)
    {
        if (!enable)
        {
            if (QueryTask() is null) return;
            Run("/Delete", "/TN", TaskName, "/F");
            return;
        }

        string xmlPath = Path.Combine(Path.GetTempPath(), $"refan-task-{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks erwartet UTF-16 mit passender XML-Deklaration.
            using (var w = new StreamWriter(xmlPath, false, Encoding.Unicode))
                BuildTask().Save(w);
            Run("/Create", "/TN", TaskName, "/XML", xmlPath, "/F");
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { }
        }
    }

    /// <summary>
    /// Wie <see cref="Apply"/>, aber ohne Adminrechte über einen kurz erhöht gestarteten Helfer (UAC-Dialog).
    /// False, wenn der Dialog abgebrochen wurde.
    /// </summary>
    public static async Task<bool> SetAsync(bool enable, bool isAdmin)
    {
        if (isAdmin)
        {
            await Task.Run(() => Apply(enable));
            return true;
        }

        Process? p;
        try
        {
            p = Process.Start(new ProcessStartInfo
            {
                FileName = ExePath,
                Arguments = $"{HelperArg} {(enable ? "on" : "off")}",
                UseShellExecute = true,
                Verb = "runas",
            });
        }
        catch (Win32Exception)
        {
            return false; // UAC abgebrochen
        }
        if (p is null) return false;
        using (p)
        {
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) throw new InvalidOperationException(
                "Die Aufgabe konnte nicht geändert werden (Details in error.log).");
        }
        return true;
    }

    /// <summary>Für den erhöhten Helfer: führt <c>--set-autostart on|off</c> aus und liefert den Exit-Code.</summary>
    public static int RunHelper(string[] args)
    {
        int i = Array.FindIndex(args, a => a.Equals(HelperArg, StringComparison.OrdinalIgnoreCase));
        string mode = i >= 0 && i + 1 < args.Length ? args[i + 1].ToLowerInvariant() : "";
        if (mode is not ("on" or "off")) return 2;
        try
        {
            Apply(mode == "on");
            return 0;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Autostart", ex);
            return 1;
        }
    }

    private static XDocument BuildTask()
    {
        return new XDocument(
            new XDeclaration("1.0", "UTF-16", null),
            new XElement(Ns + "Task", new XAttribute("version", "1.2"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Description", "Startet ReFan (Lüftersteuerung) bei der Anmeldung mit Adminrechten.")),
                // „Bei Anmeldung eines Benutzers“: Auslöser ohne UserId gilt für jeden Benutzer.
                new XElement(Ns + "Triggers",
                    new XElement(Ns + "LogonTrigger",
                        new XElement(Ns + "Enabled", "true"),
                        new XElement(Ns + "Delay", "PT5S"))),
                // Ausführen als Gruppe „Benutzer“, damit ReFan in der Sitzung des jeweils Angemeldeten startet
                // (mit dessen höchsten Rechten: Admin für Administratoren).
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "GroupId", UsersGroupSid),
                        new XElement(Ns + "RunLevel", "HighestAvailable"))),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "AllowHardTerminate", "true"),
                    new XElement(Ns + "StartWhenAvailable", "false"),
                    new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                    new XElement(Ns + "IdleSettings",
                        new XElement(Ns + "StopOnIdleEnd", "false"),
                        new XElement(Ns + "RestartOnIdle", "false")),
                    new XElement(Ns + "AllowStartOnDemand", "true"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Hidden", "false"),
                    new XElement(Ns + "RunOnlyIfIdle", "false"),
                    new XElement(Ns + "WakeToRun", "false"),
                    // Kein Zeitlimit (Standard wäre 72 h) und normale statt niedriger Priorität.
                    new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                    new XElement(Ns + "Priority", "4")),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", ExePath),
                        new XElement(Ns + "Arguments", "--minimized"),
                        new XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(ExePath))))));
    }

    private static string? CommandOf(XDocument task) =>
        task.Descendants(Ns + "Command").FirstOrDefault()?.Value.Trim().Trim('"');

    /// <summary>Die vorhandene Aufgabe, oder null, wenn es keine gibt / sie nicht lesbar ist.</summary>
    private static XDocument? QueryTask()
    {
        try
        {
            var (code, output) = Exec("/Query", "/TN", TaskName, "/XML");
            int start = output.IndexOf('<');
            if (code != 0 || start < 0) return null;
            return XDocument.Parse(output[start..]);
        }
        catch
        {
            return null;
        }
    }

    private static void Run(params string[] args)
    {
        var (code, output) = Exec(args);
        if (code != 0) throw new InvalidOperationException($"schtasks {args[0]} fehlgeschlagen ({code}): {output.Trim()}");
    }

    private static (int Code, string Output) Exec(params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit(15000);
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
