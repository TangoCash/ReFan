using Refan.App.Services;

namespace Refan.App.ViewModels;

/// <summary>Autostart mit Adminrechten (Aufgabenplanung).</summary>
public sealed partial class MainViewModel
{
    private bool _autostart, _autostartBusy;

    /// <summary>In der Simulation nicht, sonst würde eine echte Aufgabe für den Testmodus angelegt.</summary>
    public bool AutostartAvailable => !IsSimulated && !_autostartBusy;

    public bool Autostart
    {
        get => _autostart;
        set
        {
            if (value == _autostart || _autostartBusy) return;
            SetAutostartAsync(value);
        }
    }

    private void InitAutostart()
    {
        if (IsSimulated) return;
        Task.Run(() =>
        {
            // Exe verschoben oder Aufgabe im alten Format: still auf den aktuellen Stand bringen.
            if (_isAdmin && Services.Autostart.NeedsRepair())
            {
                try { Services.Autostart.Apply(true); }
                catch (Exception ex) { ErrorLog.Write("Autostart", ex); }
            }
            return Services.Autostart.IsEnabled();
        }).ContinueWith(t =>
        {
            _autostart = t.IsCompletedSuccessfully && t.Result;
            OnPropertyChanged(nameof(Autostart));
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private async void SetAutostartAsync(bool enable)
    {
        _autostartBusy = true;
        OnPropertyChanged(nameof(AutostartAvailable));
        try
        {
            if (!await Services.Autostart.SetAsync(enable, _isAdmin)) return; // UAC abgebrochen
            _autostart = await Task.Run(Services.Autostart.IsEnabled);
            if (enable && !_autostart)
                Inform?.Invoke("Autostart", "Die Aufgabe wurde angelegt, ist aber nicht lesbar. Bitte in der Aufgabenplanung prüfen.");
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Autostart", ex);
            Inform?.Invoke("Autostart", $"Autostart konnte nicht geändert werden: {ex.Message}");
        }
        finally
        {
            _autostartBusy = false;
            OnPropertyChanged(nameof(Autostart));
            OnPropertyChanged(nameof(AutostartAvailable));
        }
    }
}
