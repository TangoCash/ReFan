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

        Simulated = e.Args.Contains("--simulate", StringComparer.OrdinalIgnoreCase);
        bool minimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);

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
        _trayTimer.Tick += (_, _) => _tray.Text = "ReFan – " + (vm.TrayText is { Length: > 0 } t ? t : "läuft");
        _trayTimer.Start();

        _engine.Start();

        if (!(minimized || config.StartMinimized)) ShowMainWindow();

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
