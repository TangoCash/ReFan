using System.Windows.Threading;
using Refan.App.Mvvm;
using Refan.App.Services;
using Refan.Core.Updates;

namespace Refan.App.ViewModels;

/// <summary>Automatische Update-Prüfung über GitHub-Releases.</summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(12);

    private DispatcherTimer? _updateTimer;
    private ReleaseInfo? _availableUpdate;
    private string? _updateStatus;
    private bool _isUpdating, _isCheckingUpdates, _updateDismissed;
    private double _updateProgress;

    public string VersionText => $"Version {Updater.CurrentVersion}";

    public bool CheckForUpdates
    {
        get => Config.CheckForUpdates;
        set
        {
            Config.CheckForUpdates = value;
            OnPropertyChanged();
            MarkDirty();
            ScheduleUpdateCheck(FirstCheckDelay);
        }
    }

    public ReleaseInfo? AvailableUpdate
    {
        get => _availableUpdate;
        private set
        {
            if (!Set(ref _availableUpdate, value)) return;
            OnPropertyChanged(nameof(ShowUpdateBanner));
            OnPropertyChanged(nameof(UpdateBannerText));
        }
    }

    public bool ShowUpdateBanner => AvailableUpdate is not null && !_updateDismissed;

    public string UpdateBannerText => AvailableUpdate is { } r
        ? $"ReFan {r.Version} ist verfügbar (installiert: {Updater.CurrentVersion})."
        : "";

    public string InstallUpdateText => Updater.CanSelfUpdate ? "Jetzt aktualisieren" : "Download-Seite öffnen";

    /// <summary>Statuszeile in den Einstellungen bzw. während des Downloads im Banner.</summary>
    public string? UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }
    public bool IsUpdating { get => _isUpdating; private set => Set(ref _isUpdating, value); }
    public double UpdateProgress { get => _updateProgress; private set => Set(ref _updateProgress, value); }

    public RelayCommand CheckUpdatesNowCommand { get; private set; } = null!;
    public RelayCommand InstallUpdateCommand { get; private set; } = null!;
    public RelayCommand ShowReleaseNotesCommand { get; private set; } = null!;
    public RelayCommand DismissUpdateCommand { get; private set; } = null!;

    /// <summary>Von der App gesetzt: Hinweis im Infobereich, wenn ein Update gefunden wurde.</summary>
    public Action<ReleaseInfo>? UpdateFound { get; set; }
    /// <summary>Von der App gesetzt: neue Exe starten und diese Instanz beenden.</summary>
    public Action? RestartForUpdate { get; set; }

    private void InitUpdates()
    {
        CheckUpdatesNowCommand = new RelayCommand(_ => CheckUpdatesAsync(manual: true), _ => !_isCheckingUpdates && !IsUpdating);
        InstallUpdateCommand = new RelayCommand(_ => InstallUpdateAsync(), _ => AvailableUpdate is not null && !IsUpdating);
        ShowReleaseNotesCommand = new RelayCommand(() =>
            Updater.OpenUrl(AvailableUpdate?.PageUrl ?? ReleaseParser.ReleasesPage));
        DismissUpdateCommand = new RelayCommand(() =>
        {
            _updateDismissed = true;
            OnPropertyChanged(nameof(ShowUpdateBanner));
        });

        _updateTimer = new DispatcherTimer();
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = CheckInterval;
            CheckUpdatesAsync(manual: false);
        };
        ScheduleUpdateCheck(FirstCheckDelay);
    }

    private void ScheduleUpdateCheck(TimeSpan delay)
    {
        if (_updateTimer is null) return;
        _updateTimer.Stop();
        if (!Config.CheckForUpdates) return;
        _updateTimer.Interval = delay;
        _updateTimer.Start();
    }

    private async void CheckUpdatesAsync(bool manual)
    {
        if (_isCheckingUpdates || IsUpdating) return;
        _isCheckingUpdates = true;
        if (manual) UpdateStatus = "Suche nach Updates …";
        try
        {
            var release = await Updater.CheckAsync();
            if (release is null)
            {
                if (manual) UpdateStatus = $"ReFan {Updater.CurrentVersion} ist aktuell.";
                return;
            }
            bool isNew = AvailableUpdate?.Version != release.Version;
            if (manual) _updateDismissed = false;
            AvailableUpdate = release;
            OnPropertyChanged(nameof(ShowUpdateBanner));
            UpdateStatus = $"ReFan {release.Version} ist verfügbar.";
            if (isNew && !manual) UpdateFound?.Invoke(release);
        }
        catch (Exception ex)
        {
            if (manual) UpdateStatus = $"Update-Prüfung fehlgeschlagen: {ex.Message}";
            else ErrorLog.Write("Update-Prüfung", ex);
        }
        finally
        {
            _isCheckingUpdates = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private async void InstallUpdateAsync()
    {
        if (AvailableUpdate is not { } release || IsUpdating) return;
        if (!Updater.CanSelfUpdate || release.AssetUrl is null)
        {
            Updater.OpenUrl(release.PageUrl);
            return;
        }
        if (Confirm?.Invoke("Update installieren",
                $"ReFan {release.Version} herunterladen und installieren?\n\n" +
                "Die Lüfter gehen dabei kurz an das BIOS zurück, danach startet ReFan neu.") == false)
            return;

        IsUpdating = true;
        UpdateProgress = 0;
        UpdateStatus = $"Lade ReFan {release.Version} …";
        try
        {
            SaveNow();
            await Updater.InstallAsync(release, new Progress<double>(p => UpdateProgress = p * 100));
            UpdateStatus = "Starte neu …";
            RestartForUpdate?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Update", ex);
            IsUpdating = false;
            UpdateStatus = $"Update fehlgeschlagen: {ex.Message}";
            if (ex is UnauthorizedAccessException)
            {
                Inform?.Invoke("Update fehlgeschlagen",
                    "Die Exe konnte nicht ersetzt werden (fehlende Schreibrechte im Programmordner).\n" +
                    "Die Download-Seite wird geöffnet; bitte die neue Version manuell ersetzen.");
                Updater.OpenUrl(release.PageUrl);
            }
        }
        finally
        {
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
