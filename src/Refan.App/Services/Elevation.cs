using System.Diagnostics;
using System.Security.Principal;

namespace Refan.App.Services;

public static class Elevation
{
    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Startet die App mit Adminrechten neu. False, wenn der UAC-Dialog abgebrochen wurde.</summary>
    public static bool TryRestartElevated(string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Environment.ProcessPath!,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
            });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
