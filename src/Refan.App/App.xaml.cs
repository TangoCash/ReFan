using System.IO;
using System.Windows;
using System.Windows.Threading;
using Refan.App.Services;
using Refan.App.ViewModels;
using Refan.App.Views;
using Refan.Core.Config;
using Refan.Core.Engine;
using Refan.Core.Hardware;

namespace Refan.App;

public partial class App : Application
{
    private const string MutexName = @"Local\Refan.SingleInstance";
    private Mutex? _mutex;
    private FanEngine? _engine;
    private MainViewModel? _vm;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private FlyoutWindow? _flyout;
    private TrayTooltipWindow? _trayTooltip;
    private DispatcherTimer? _trayTimer;
    private bool _shuttingDown;

    public bool Simulated { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Hilfsmodus beim Entwickeln: Logo als .ico exportieren (für das Exe-Icon).
        int exportIdx = Array.FindIndex(e.Args, a => a.Equals("--export-icon", StringComparison.OrdinalIgnoreCase));
        if (exportIdx >= 0 && exportIdx + 1 < e.Args.Length)
        {
            File.WriteAllBytes(e.Args[exportIdx + 1], Logo.BuildIco(16, 20, 24, 32, 40, 48, 64, 128, 256));
            Shutdown();
            return;
        }

        // Erhöhter Helfer für die Autostart-Einstellung: Aufgabe ändern und sofort beenden.
        if (e.Args.Contains(Autostart.HelperArg, StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(Autostart.RunHelper(e.Args));
            return;
        }

        // Erhöhter Helfer der Installation: nach Programme kopieren, Verknüpfung, installierte Exe starten.
        if (e.Args.Contains(Installer.HelperArg, StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(Installer.RunHelper(e.Args));
            return;
        }

        Simulated = e.Args.Contains("--simulate", StringComparer.OrdinalIgnoreCase);
        bool minimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);

        bool updated = e.Args.Contains("--updated", StringComparer.OrdinalIgnoreCase);
        WaitForPreviousInstance(e.Args);
        Updater.CleanupLeftovers();

        // Gestartet aus Downloads o. Ä.: nach Programme installieren und die installierte Exe übernehmen lassen.
        if (!Simulated && Installer.HandOff(e.Args, Elevation.IsAdministrator()))
        {
            Shutdown();
            return;
        }

        // Zwei Instanzen würden sich gegenseitig die Lüfter verstellen.
        _mutex = new Mutex(true, MutexName + (Simulated ? ".sim" : ""), out bool created);
        if (!created)
        {
            MessageBox.Show("ReFan läuft bereits (siehe Infobereich der Taskleiste).", "Refan",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _mutex = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, _) => StopEngine();

        string configPath = Simulated ? SimConfigPath : ConfigStore.DefaultPath;
        var config = ConfigStore.Load(configPath);
        bool isAdmin = Elevation.IsAdministrator();
        IHardwareProvider hw = Simulated ? new SimulatedHardwareProvider() : new LhmHardwareProvider();

        _engine = new FanEngine(hw, config);
        _vm = new MainViewModel(_engine, configPath, Simulated, isAdmin, Simulated || LhmHardwareProvider.IsPawnIoInstalled());
        _window = new MainWindow(_vm, this);

        _flyout = new FlyoutWindow(_vm, this);
        var vm = _vm;
        _tray = new TrayIcon(ShowMainWindow, ExitApp, () => _flyout.Toggle(),
            () => vm.Profiles.Select(p => (p.Name, p.IsActive, (Action)(() => vm.ActivateProfile(p)))).ToList());
        _trayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _trayTooltip = new TrayTooltipWindow();
        _tray.HoverStarted += pos =>
        {
            if (_flyout.IsVisible) return;
            _trayTooltip.Update(vm.GetTrayInfo());
            _trayTooltip.ShowNear(pos, System.Windows.Forms.Screen.FromPoint(pos).WorkingArea);
        };
        _tray.HoverEnded += () => _trayTooltip.Hide();
        // Werte aktualisieren, solange der Tooltip offen ist.
        _trayTimer.Tick += (_, _) => { if (_trayTooltip.IsVisible) _trayTooltip.Update(vm.GetTrayInfo()); };
        _trayTimer.Start();

        vm.Warn = (title, text) => _tray?.ShowBalloon(title, text, ShowMainWindow, warning: true);
        vm.UpdateFound = release => _tray?.ShowBalloon("ReFan-Update verfügbar",
            $"Version {release.Version} ist erschienen. Klicken zum Öffnen.", ShowMainWindow);
        vm.RestartForUpdate = RestartForUpdate;

        _engine.Start();

        if (!(minimized || config.StartMinimized)) ShowMainWindow();
        // Minimiert gestartet: kurz das Logo zeigen, damit man sieht, dass ReFan läuft.
        else new SplashWindow().Show();
        if (updated)
            _tray.ShowBalloon("ReFan aktualisiert", $"ReFan {Updater.CurrentVersion} läuft.");

        // --flyout: Flyout direkt öffnen (z. B. für eine Verknüpfung oder Tastenkürzel).
        if (e.Args.Contains("--flyout", StringComparer.OrdinalIgnoreCase))
        {
            var once = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            once.Tick += (_, _) => { once.Stop(); _flyout.Toggle(); };
            once.Start();
        }
    }

    private static string SimConfigPath => Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "config.sim.json");

    public void ShowMainWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void ExitApp()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        _vm?.SaveNow();
        StopEngine();
        _trayTimer?.Stop();
        _tray?.Dispose();
        _tray = null;
        _window?.ForceClose();
        _flyout?.Close();
        _trayTooltip?.Close();
        Shutdown();
    }

    /// <summary>Gibt Mutex frei und startet mit Adminrechten neu.</summary>
    public void RestartElevated()
    {
        _vm?.SaveNow();
        StopEngine();
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        _mutex = null;
        if (Elevation.TryRestartElevated(Simulated ? "--simulate" : ""))
        {
            ExitApp();
            return;
        }
        // UAC abgebrochen: normal weiterlaufen.
        MessageBox.Show("Neustart abgebrochen. Bitte Refan neu starten, um die Lüftersteuerung fortzusetzen.",
            "Refan", MessageBoxButton.OK, MessageBoxImage.Warning);
        ExitApp();
    }

    /// <summary>Nach dem Austausch der Exe: Lüfter ans BIOS, Mutex frei, neue Version starten.</summary>
    private void RestartForUpdate()
    {
        _vm?.SaveNow();
        StopEngine();
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        _mutex = null;
        try
        {
            Updater.StartNewInstance(Simulated ? "--simulate" : "");
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Update-Neustart", ex);
            MessageBox.Show("Das Update ist installiert, ReFan konnte aber nicht neu gestartet werden. Bitte manuell starten.",
                "ReFan", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        ExitApp();
    }

    /// <summary>--wait-pid N: warten, bis die alte Instanz (nach einem Update) beendet ist.</summary>
    private static void WaitForPreviousInstance(string[] args)
    {
        int i = Array.FindIndex(args, a => a.Equals("--wait-pid", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out int pid)) return;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            p.WaitForExit(15000);
        }
        catch (ArgumentException) { /* schon beendet */ }
        catch (InvalidOperationException) { }
    }

    private void StopEngine()
    {
        try { _engine?.Dispose(); } catch { /* Lüfter best effort zurück an BIOS */ }
        _engine = null;
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var log = Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "error.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"[{DateTime.Now:s}] {e.Exception}\n\n");
        }
        catch { }
        MessageBox.Show($"Unerwarteter Fehler:\n{e.Exception.Message}", "ReFan", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        ExitApp();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        StopEngine();
        _tray?.Dispose();
        if (_mutex is not null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _mutex.Dispose();
        }
        base.OnExit(e);
    }
}
