using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Refan.App.Mvvm;
using Refan.App.Services;
using Refan.Core.Config;
using Refan.Core.Curves;
using Refan.Core.Engine;
using Refan.Core.Hardware;

namespace Refan.App.ViewModels;

public sealed record TrayInfo(
    string Header,
    IReadOnlyList<(string Name, string Value)> Temperatures,
    IReadOnlyList<(string Name, string Percent, string Rpm)> Fans);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly FanEngine _engine;
    private readonly string _configPath;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _saveTimer;
    private readonly Dictionary<string, SensorViewModel> _sensorById = [];
    private int _snapshotPending;
    private bool _isLoading = true, _showHidden, _showSettings;
    private string? _errorText;
    private readonly bool _isAdmin;

    public MainViewModel(FanEngine engine, string configPath, bool simulated, bool isAdmin, bool pawnIoInstalled)
    {
        _engine = engine;
        _configPath = configPath;
        _dispatcher = Dispatcher.CurrentDispatcher;
        IsSimulated = simulated;
        _isAdmin = isAdmin;
        ShowAdminBanner = !simulated && !isAdmin;
        ShowPawnIoBanner = !simulated && !pawnIoInstalled;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (_, _) => SaveNow();

        ControlsView = CollectionViewSource.GetDefaultView(Controls);
        ControlsView.Filter = o => ShowHidden || o is ControlViewModel { Hidden: false };

        AddGraphCurveCommand = new RelayCommand(() => AddCurve(new GraphCurve
        {
            Name = "Graph",
            SensorId = TemperatureSensors.FirstOrDefault()?.Id,
        }));
        AddFlatCurveCommand = new RelayCommand(() => AddCurve(new FlatCurve { Name = "Flach", Value = 50 }));
        AddMixCurveCommand = new RelayCommand(() => AddCurve(new MixCurve { Name = "Mix" }));
        ToggleSettingsCommand = new RelayCommand(() => ShowSettings = !ShowSettings);
        ActivateProfileCommand = new RelayCommand(p => { if (p is ProfileViewModel pv) ActivateProfile(pv); });
        AddProfileCommand = new RelayCommand(AddProfile);
        RenameProfileCommand = new RelayCommand(p => { if (p is ProfileViewModel pv) RenameProfile(pv); });
        DeleteProfileCommand = new RelayCommand(p => { if (p is ProfileViewModel pv) DeleteProfile(pv); });
        InitUpdates();
        InitAutostart();

        engine.Ready += () => _dispatcher.BeginInvoke(OnEngineReady);
        engine.Updated += OnEngineUpdated;
        engine.Reinitialized += reason => ErrorLog.Write("Hardware", reason);
        engine.FanSensorsUnavailable += hardware =>
        {
            string text = $"{NoRpmPrefix} „{hardware}“: Alle Lüfter melden auch nach mehreren Neuinitialisierungen 0 RPM. " +
                          "Drehzahlanzeige und Steuerung dieses Chips arbeiten vermutlich nicht. Bitte ReFan neu starten (Details in error.log).";
            ErrorLog.Write("Hardware", text);
            _dispatcher.BeginInvoke(() =>
            {
                ErrorText = text;
                Warn?.Invoke("ReFan: keine Lüfterdrehzahlen", $"Von „{hardware}“ kommen keine Drehzahlen. Bitte ReFan neu starten.");
            });
        };
        engine.FanSensorsRecovered += hardware =>
        {
            ErrorLog.Write("Hardware", $"Drehzahlen von „{hardware}“ sind wieder da.");
            _dispatcher.BeginInvoke(() => { if (ErrorText?.StartsWith(NoRpmPrefix) == true) ErrorText = null; });
        };
        engine.TickFailed += ex =>
        {
            ErrorLog.Write("Regelkreis", ex);
            _dispatcher.BeginInvoke(() => ErrorText = $"Fehler im Regelkreis: {ex.Message} (Details in error.log)");
        };
    }

    public AppConfig Config => _engine.Config;
    public object SyncRoot => _engine.SyncRoot;

    public ObservableCollection<ControlViewModel> Controls { get; } = [];
    public ICollectionView ControlsView { get; }
    public ObservableCollection<CurveViewModel> Curves { get; } = [];
    /// <summary>„Manuell“ + alle Kurven, für die Auswahl in den Steuerungen.</summary>
    public ObservableCollection<object> CurveChoices { get; } = [ManualChoice.Instance];
    public ObservableCollection<SensorViewModel> TemperatureSensors { get; } = [];
    public ObservableCollection<SensorGroupViewModel> SensorGroups { get; } = [];
    public ObservableCollection<ProfileViewModel> Profiles { get; } = [];
    /// <summary>Graph-Kurven mit Temperaturquelle: im Flyout unter dem Kurvennamen angezeigt.</summary>
    public ObservableCollection<GraphCurveViewModel> KeyCurves { get; } = [];
    public IEnumerable<ControlViewModel> VisibleControls => Controls.Where(c => !c.Hidden);

    public ProfileViewModel? ActiveProfile => Profiles.FirstOrDefault(p => p.IsActive);

    public bool IsSimulated { get; }
    public bool ShowAdminBanner { get; }
    public bool ShowPawnIoBanner { get; }
    public string ProviderName => _engine.ProviderName;

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public string? ErrorText { get => _errorText; private set => Set(ref _errorText, value); }
    public bool HasNoControls => !IsLoading && Controls.Count == 0;

    public bool ShowSettings { get => _showSettings; set => Set(ref _showSettings, value); }

    public bool ShowHidden
    {
        get => _showHidden;
        set { if (Set(ref _showHidden, value)) ControlsView.Refresh(); }
    }

    public int UpdateIntervalMs
    {
        get => Config.UpdateIntervalMs;
        set { Config.UpdateIntervalMs = Math.Clamp(value, 250, 5000); OnPropertyChanged(); Changed(); }
    }

    public bool MinimizeToTray
    {
        get => Config.MinimizeToTray;
        set { Config.MinimizeToTray = value; OnPropertyChanged(); MarkDirty(); }
    }

    public bool StartMinimized
    {
        get => Config.StartMinimized;
        set { Config.StartMinimized = value; OnPropertyChanged(); MarkDirty(); }
    }

    public RelayCommand AddGraphCurveCommand { get; }
    public RelayCommand AddFlatCurveCommand { get; }
    public RelayCommand AddMixCurveCommand { get; }
    public RelayCommand ToggleSettingsCommand { get; }
    public RelayCommand ActivateProfileCommand { get; }
    public RelayCommand AddProfileCommand { get; }
    public RelayCommand RenameProfileCommand { get; }
    public RelayCommand DeleteProfileCommand { get; }

    /// <summary>Vom Fenster gesetzt: fragt einen Text ab (Titel, Vorgabe) → Eingabe oder null.</summary>
    public Func<string, string, string?>? Prompt { get; set; }

    /// <summary>Wird vom Fenster gesetzt, um den Kurveneditor zu öffnen.</summary>
    public Action<GraphCurveViewModel>? EditCurveRequested { get; set; }
    public Func<string, string, bool>? Confirm { get; set; }
    public Action<string, string>? Inform { get; set; }
    /// <summary>Von der App gesetzt: Warnung als Benachrichtigung am Tray-Icon (Fenster ist evtl. versteckt).</summary>
    public Action<string, string>? Warn { get; set; }

    private const string NoRpmPrefix = "Keine Lüfterdrehzahlen von";

    /// <summary>Kurzinfo für den Tray-Tooltip.</summary>
    /// <summary>Inhalt des Tray-Tooltips: Profil, Temperaturen (Kurvennamen wie im Flyout) und Lüfter.</summary>
    public TrayInfo GetTrayInfo()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        string header = "ReFan" + (ActiveProfile is { } p ? $" · Profil {p.Name}" : "");
        var temps = KeyCurves.Where(c => c.Temperature is not null)
            .Select(c => (c.Name, $"{c.Temperature!.Value.ToString("0.0", culture)} °C")).ToList();
        var fans = VisibleControls
            .Select(c => (c.Name, c.PercentText, c.RpmText)).ToList();
        return new TrayInfo(header, temps, fans);
    }

    public void MarkDirty()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Konfiguration hat sich geändert: speichern und sofort neu regeln.</summary>
    public void Changed()
    {
        // Änderungen landen automatisch im aktiven Profil.
        if (ActiveProfile is { } p)
            lock (SyncRoot) ProfileLogic.Capture(p.Model, Config.Controls);
        MarkDirty();
        _engine.Poke();
    }

    public void ActivateProfile(ProfileViewModel profile)
    {
        lock (SyncRoot)
        {
            ProfileLogic.Apply(profile.Model, Config.Controls, Config.Curves.Select(c => c.Id).ToHashSet());
            Config.ActiveProfileId = profile.Id;
        }
        foreach (var p in Profiles) p.IsActive = p == profile;
        foreach (var c in Controls) c.RefreshAll();
        OnPropertyChanged(nameof(ActiveProfile));
        Changed();
    }

    private void AddProfile()
    {
        var name = Prompt?.Invoke("Neues Profil", $"Profil {Profiles.Count + 1}");
        if (string.IsNullOrWhiteSpace(name)) return;
        var profile = new Profile { Name = name.Trim() };
        lock (SyncRoot)
        {
            ProfileLogic.Capture(profile, Config.Controls); // startet als Kopie des aktuellen Zustands
            Config.Profiles.Add(profile);
        }
        var vm = new ProfileViewModel(profile, this);
        Profiles.Add(vm);
        ActivateProfile(vm);
    }

    private void RenameProfile(ProfileViewModel profile)
    {
        var name = Prompt?.Invoke("Profil umbenennen", profile.Name);
        if (!string.IsNullOrWhiteSpace(name)) profile.Name = name;
    }

    private void DeleteProfile(ProfileViewModel profile)
    {
        if (Profiles.Count <= 1)
        {
            Inform?.Invoke("Profil löschen", "Das letzte Profil kann nicht gelöscht werden.");
            return;
        }
        if (Confirm?.Invoke("Profil löschen", $"Profil „{profile.Name}“ wirklich löschen?") == false) return;
        lock (SyncRoot) Config.Profiles.Remove(profile.Model);
        Profiles.Remove(profile);
        if (profile.IsActive) ActivateProfile(Profiles[0]);
        MarkDirty();
    }

    public void RebuildKeyCurves()
    {
        var wanted = Curves.OfType<GraphCurveViewModel>().Where(c => c.SelectedSensor is not null).ToList();
        if (wanted.SequenceEqual(KeyCurves)) return;
        KeyCurves.Clear();
        foreach (var c in wanted) KeyCurves.Add(c);
    }

    public void RefreshControlsView()
    {
        ControlsView.Refresh();
        OnPropertyChanged(nameof(VisibleControls));
    }

    public void SaveNow()
    {
        _saveTimer.Stop();
        try
        {
            lock (SyncRoot) ConfigStore.Save(Config, _configPath);
        }
        catch (Exception ex)
        {
            ErrorText = $"Konfiguration konnte nicht gespeichert werden: {ex.Message}";
        }
    }

    private void OnEngineReady()
    {
        IsLoading = false;
        if (_engine.Status == EngineStatus.Failed)
        {
            ErrorText = $"Hardware konnte nicht initialisiert werden: {_engine.Error}";
            OnPropertyChanged(nameof(HasNoControls));
            return;
        }

        foreach (var s in _engine.Sensors)
        {
            var vm = new SensorViewModel(s, this);
            _sensorById[s.Id] = vm;
            if (s.Kind == SensorKind.Temperature) TemperatureSensors.Add(vm);
        }
        foreach (var g in _sensorById.Values.GroupBy(s => s.HardwareName))
            SensorGroups.Add(SensorGroupViewModel.Create(g.Key, g));

        List<Curve> curves;
        lock (SyncRoot)
        {
            if (!Config.Initialized)
            {
                // Erster Start: eine Kurve auf der wärmsten CPU-/GPU-Temperatur als Ausgangspunkt.
                var src = _engine.Sensors.Where(s => s.Kind == SensorKind.Temperature)
                    .OrderByDescending(s => s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) || s.HardwareName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault();
                if (src is not null) Config.Curves.Add(new GraphCurve { Name = "CPU", SensorId = src.Id });
                Config.Curves.Add(new FlatCurve { Name = "Flach", Value = 100 });
                Config.Initialized = true;
            }
            curves = [.. Config.Curves];
        }
        foreach (var c in curves) AddCurveViewModel(c);
        RebuildMixEntries();
        RebuildKeyCurves();

        lock (SyncRoot)
        {
            foreach (var hc in _engine.Controls)
            {
                var cfg = Config.Controls.First(c => c.HardwareId == hc.Id);
                Controls.Add(new ControlViewModel(cfg, hc, this));
            }
        }
        OnPropertyChanged(nameof(HasNoControls));
        lock (SyncRoot) ProfileLogic.EnsureDefaults(Config);
        foreach (var p in Config.Profiles)
            Profiles.Add(new ProfileViewModel(p, this) { IsActive = p.Id == Config.ActiveProfileId });
        OnPropertyChanged(nameof(ActiveProfile));
        OnPropertyChanged(nameof(VisibleControls));
        RebuildKeyCurves();
        if (_engine.Snapshot is { } snap) Apply(snap);
        MarkDirty();
    }

    private void OnEngineUpdated(EngineSnapshot snap)
    {
        // Snapshots zusammenfassen, falls das UI hinterherhängt.
        if (Interlocked.Exchange(ref _snapshotPending, 1) == 1) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Interlocked.Exchange(ref _snapshotPending, 0);
            Apply(_engine.Snapshot ?? snap);
        });
    }

    private void Apply(EngineSnapshot snap)
    {
        foreach (var (id, value) in snap.Sensors)
            if (_sensorById.TryGetValue(id, out var vm)) vm.Update(value);
        foreach (var c in Curves) c.Update(snap);
        foreach (var c in Controls) c.Update(snap.Controls.GetValueOrDefault(c.HardwareId));
        // Ein erfolgreicher Tick beendet einen früheren Regelkreis-Fehler.
        if (ErrorText?.StartsWith("Fehler im Regelkreis") == true) ErrorText = null;
    }

    private CurveViewModel AddCurveViewModel(Curve c)
    {
        CurveViewModel vm = c switch
        {
            GraphCurve g => new GraphCurveViewModel(g, this),
            FlatCurve f => new FlatCurveViewModel(f, this),
            MixCurve m => new MixCurveViewModel(m, this),
            _ => throw new NotSupportedException(c.GetType().Name),
        };
        Curves.Add(vm);
        CurveChoices.Add(vm);
        return vm;
    }

    private void AddCurve(Curve curve)
    {
        lock (SyncRoot) Config.Curves.Add(curve);
        var vm = AddCurveViewModel(curve);
        RebuildMixEntries();
        RebuildKeyCurves();
        Changed();
        if (vm is GraphCurveViewModel g) EditCurveRequested?.Invoke(g);
    }

    public void DeleteCurve(CurveViewModel curve)
    {
        var users = Controls.Where(c => (c.SelectedChoice as CurveViewModel) == curve).Select(c => c.Name)
            .Concat(Curves.OfType<MixCurveViewModel>().Where(m => m.Mix.CurveIds.Contains(curve.Id)).Select(m => m.Name))
            .Concat(Profiles.Where(p => p.Model.Controls.Values.Any(s => s.CurveId == curve.Id)).Select(p => $"Profil {p.Name}"))
            .Distinct()
            .ToList();
        if (users.Count > 0)
        {
            Inform?.Invoke("Kurve wird verwendet",
                $"„{curve.Name}“ wird noch verwendet von: {string.Join(", ", users)}.\nBitte dort zuerst eine andere Kurve wählen.");
            return;
        }
        if (Confirm?.Invoke("Kurve löschen", $"Kurve „{curve.Name}“ wirklich löschen?") == false) return;

        lock (SyncRoot) Config.Curves.Remove(curve.Model);
        Curves.Remove(curve);
        CurveChoices.Remove(curve);
        foreach (var c in Controls) c.RefreshChoice();
        RebuildMixEntries();
        RebuildKeyCurves();
        Changed();
    }

    public void EditCurve(GraphCurveViewModel curve) => EditCurveRequested?.Invoke(curve);

    private void RebuildMixEntries()
    {
        foreach (var m in Curves.OfType<MixCurveViewModel>()) m.RebuildEntries(Curves);
    }

    public SensorViewModel? FindSensor(string? id) => id is null ? null : _sensorById.GetValueOrDefault(id);
}
