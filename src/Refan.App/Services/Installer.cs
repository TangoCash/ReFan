using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Refan.Core.Updates;

namespace Refan.App.Services;

/// <summary>
/// Installiert die Single-File-Exe beim Start nach „C:\Program Files\ReFan“ und legt eine
/// Desktop-Verknüpfung an. Danach startet die installierte Exe, die gestartete Kopie beendet sich.
/// <c>--portable</c> überspringt das; normale Builds (dotnet run) und die Simulation ebenfalls.
/// </summary>
public static class Installer
{
    public const string HelperArg = "--install";
    public const string PortableArg = "--portable";
    private const string ShortcutName = "ReFan.lnk";

    public static string InstallDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ReFan");
    public static string InstalledExe { get; } = Path.Combine(InstallDir, "ReFan.exe");

    private static string ExePath => Environment.ProcessPath!;

    public static bool IsInstalledCopy =>
        Environment.ProcessPath is { } p && string.Equals(Path.GetFullPath(p), InstalledExe, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Beim Start aufrufen. True: die installierte Exe wurde gestartet, diese Instanz soll sich beenden.
    /// False: hier normal weiterlaufen (schon installiert, portabel oder Installation abgebrochen).
    /// </summary>
    public static bool HandOff(string[] args, bool isAdmin)
    {
        if (IsInstalledCopy)
        {
            TryEnsureShortcut();
            return false;
        }
        if (!Updater.CanSelfUpdate || args.Contains(PortableArg, StringComparer.OrdinalIgnoreCase)) return false;

        string passArgs = PassThrough(args);
        try
        {
            if (NeedsCopy())
            {
                if (!isAdmin) return RunElevatedHelper(passArgs);
                Install();
            }
            TryEnsureShortcut();
            Start(InstalledExe, passArgs);
            return true;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Installation", ex);
            return false; // dann eben portabel weiterlaufen
        }
    }

    /// <summary>Für den erhöhten Helfer: installieren, Verknüpfung anlegen, installierte Exe starten.</summary>
    public static int RunHelper(string[] args)
    {
        try
        {
            Install();
            TryEnsureShortcut();
            Start(InstalledExe, PassThrough(args));
            return 0;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Installation", ex);
            return 1;
        }
    }

    /// <summary>Nicht installiert, oder die installierte Version ist älter als diese.</summary>
    private static bool NeedsCopy()
    {
        if (!File.Exists(InstalledExe)) return true;
        var fv = FileVersionInfo.GetVersionInfo(InstalledExe);
        var installed = new Version(fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart);
        return ReleaseParser.IsNewer(Updater.CurrentVersion, installed);
    }

    private static void Install()
    {
        Directory.CreateDirectory(InstallDir);
        string tmp = InstalledExe + ".download";
        File.Copy(ExePath, tmp, overwrite: true);
        // Läuft die alte Version noch, lässt sie sich nicht überschreiben, wohl aber umbenennen.
        if (File.Exists(InstalledExe)) File.Move(InstalledExe, InstalledExe + ".old", overwrite: true);
        File.Move(tmp, InstalledExe);
    }

    private static bool RunElevatedHelper(string passArgs)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = ExePath,
                Arguments = $"{HelperArg} {passArgs}".Trim(),
                UseShellExecute = true,
                Verb = "runas",
            });
            if (p is null) return false;
            p.WaitForExit();
            return p.ExitCode == 0; // der Helfer hat die installierte Exe gestartet
        }
        catch (Win32Exception)
        {
            return false; // UAC abgebrochen: portabel weiterlaufen
        }
    }

    private static void Start(string exe, string args) =>
        Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = InstallDir })?.Dispose();

    /// <summary>Nur die Startoptionen weiterreichen, nicht die Helfer-Schalter.</summary>
    private static string PassThrough(string[] args) =>
        string.Join(' ', args.Where(a => a is "--minimized" or "--flyout"));

    private const string ShortcutArgs = "--minimized";

    /// <summary>
    /// Legt die Desktop-Verknüpfung an, wenn es keine gibt. Eine von ReFan angelegte Verknüpfung
    /// (Ziel = installierte Exe) ohne die aktuellen Argumente wird angepasst; fremde bleiben unberührt.
    /// </summary>
    private static void TryEnsureShortcut()
    {
        try
        {
            string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            string userLink = Path.Combine(userDesktop, ShortcutName);
            string publicLink = Path.Combine(publicDesktop, ShortcutName);

            if (File.Exists(userLink)) RepairShortcut(userLink);
            else if (File.Exists(publicLink)) RepairShortcut(publicLink);
            else SaveShortcut(userLink, (IShellLinkW)new ShellLink());
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Verknüpfung", ex);
        }
    }

    private static void RepairShortcut(string path)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(path, 0);
            var sb = new System.Text.StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            if (!string.Equals(sb.ToString(), InstalledExe, StringComparison.OrdinalIgnoreCase)) return;
            sb.Clear();
            link.GetArguments(sb, sb.Capacity);
            if (sb.ToString() == ShortcutArgs) return;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
        SaveShortcut(path, (IShellLinkW)new ShellLink());
    }

    private static void SaveShortcut(string path, IShellLinkW link)
    {
        try
        {
            link.SetPath(InstalledExe);
            link.SetArguments(ShortcutArgs);
            link.SetWorkingDirectory(InstallDir);
            link.SetDescription("ReFan – Lüftersteuerung");
            link.SetIconLocation(InstalledExe, 0);
            // „Als Administrator ausführen“: ReFan braucht Adminrechte für die Mainboard-Lüfter.
            ((IShellLinkDataList)link).GetFlags(out uint flags);
            ((IShellLinkDataList)link).SetFlags(flags | SLDF_RUNAS_USER);
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    private const uint SLDF_RUNAS_USER = 0x2000;

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("45E2B4AE-B1C3-11D0-B92F-00A0C90312E1")]
    private interface IShellLinkDataList
    {
        void AddDataBlock(IntPtr pDataBlock);
        void CopyDataBlock(uint dwSig, out IntPtr ppDataBlock);
        void RemoveDataBlock(uint dwSig);
        void GetFlags(out uint pdwFlags);
        void SetFlags(uint dwFlags);
    }
}
