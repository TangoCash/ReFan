using System.Diagnostics;
using Refan.Core.Config;
using Refan.Core.Curves;
using Refan.Core.Hardware;

namespace Refan.Core.Engine;

/// <summary>Unveränderlicher Zustand nach einem Tick, sicher vom UI-Thread lesbar.</summary>
public sealed record EngineSnapshot(
    IReadOnlyDictionary<string, float?> Sensors,
    IReadOnlyDictionary<string, float?> Curves,
    IReadOnlyDictionary<string, float?> CurveInputs,
    IReadOnlyDictionary<string, ControlState> Controls);

public sealed record ControlState(float? Percent, float? Rpm, float? Target, bool Failsafe);

public enum EngineStatus { Starting, Running, Failed, Stopped }

/// <summary>
/// Liest Sensoren, wertet Kurven aus und setzt Lüfter. Läuft auf einem eigenen Thread,
/// weil Hardwarezugriffe blockieren können. Änderungen an Listen der Konfiguration
/// müssen unter <see cref="SyncRoot"/> erfolgen.
/// </summary>
public sealed class FanEngine : IDisposable
{
    private readonly IHardwareProvider _hw;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Dictionary<string, float> _applied = [];
    private readonly Dictionary<string, DateTime> _appliedAt = [];
    private readonly ZeroRpmWatchdog _watchdog = new();
    private readonly Stopwatch _sinceStart = new();
    private Thread? _thread;
    private volatile bool _running;

    public FanEngine(IHardwareProvider hw, AppConfig config)
    {
        _hw = hw;
        Config = config;
    }

    public object SyncRoot { get; } = new();
    public AppConfig Config { get; }
    public string ProviderName => _hw.Name;
    public EngineStatus Status { get; private set; } = EngineStatus.Starting;
    public string? Error { get; private set; }

    /// <summary>Gefunden nach dem Start; Werte nur über Snapshots lesen.</summary>
    public IReadOnlyList<HwSensor> Sensors => _hw.Sensors;
    public IReadOnlyList<HwControl> Controls => _hw.Controls;
    public EngineSnapshot? Snapshot { get; private set; }

    /// <summary>Hardware erkannt (oder fehlgeschlagen); Engine-Thread.</summary>
    public event Action? Ready;
    /// <summary>Ein Tick ist fehlgeschlagen (nur bei neuer Fehlermeldung); Engine-Thread.</summary>
    public event Action<Exception>? TickFailed;
    /// <summary>Neuer Snapshot verfügbar; Engine-Thread.</summary>
    public event Action<EngineSnapshot>? Updated;
    /// <summary>Hardware wurde neu initialisiert (Grund als Text); Engine-Thread.</summary>
    public event Action<string>? Reinitialized;
    /// <summary>Alle Versuche erfolglos: von dieser Hardware kommen keine Drehzahlen; Engine-Thread.</summary>
    public event Action<string>? FanSensorsUnavailable;
    /// <summary>Nach <see cref="FanSensorsUnavailable"/> kommen doch wieder Drehzahlen; Engine-Thread.</summary>
    public event Action<string>? FanSensorsRecovered;

    public void Start()
    {
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "Refan engine" };
        _thread.Start();
    }

    /// <summary>Sofort einen Tick auslösen (z. B. nach einer Änderung im UI).</summary>
    public void Poke() => _wake.Set();

    private void Run()
    {
        try
        {
            _hw.Open();
            lock (SyncRoot) SyncControls();
            Status = EngineStatus.Running;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Status = EngineStatus.Failed;
            Ready?.Invoke();
            return;
        }
        Ready?.Invoke();
        _sinceStart.Start();

        var sw = Stopwatch.StartNew();
        double last = 0;
        while (_running)
        {
            double now = sw.Elapsed.TotalSeconds;
            try
            {
                Tick(Math.Clamp(now - last, 0.05, 10));
                Error = null;
                CheckWatchdog();
            }
            catch (Exception ex)
            {
                // Nicht still verschlucken: UI zeigt den Fehler, Log hält Details fest.
                bool first = Error != ex.Message;
                Error = ex.Message;
                if (first) TickFailed?.Invoke(ex);
            }
            last = now;
            _wake.WaitOne(Math.Clamp(Config.UpdateIntervalMs, 100, 10_000));
        }

        RestoreDefaults();
    }

    /// <summary>Für jede gefundene Steuerung einen Konfigurationseintrag sicherstellen.</summary>
    private void SyncControls()
    {
        foreach (var c in _hw.Controls)
        {
            if (Config.Controls.All(cc => cc.HardwareId != c.Id))
                Config.Controls.Add(new ControlConfig { HardwareId = c.Id });
        }
    }

    internal void Tick(double dt)
    {
        _hw.Update();

        var sensors = new Dictionary<string, float?>();
        foreach (var s in _hw.Sensors) sensors.TryAdd(s.Id, s.Value);
        var curveValues = new Dictionary<string, float?>();
        var curveInputs = new Dictionary<string, float?>();
        var controlStates = new Dictionary<string, ControlState>();

        lock (SyncRoot)
        {
            var ctx = new TickContext(this, sensors, curveValues, dt);
            foreach (var curve in Config.Curves) ctx.GetCurveValue(curve.Id);
            foreach (var curve in Config.Curves.OfType<GraphCurve>())
                curveInputs[curve.Id] = curve.LastTemperature;

            foreach (var hc in _hw.Controls)
            {
                var cfg = Config.Controls.FirstOrDefault(c => c.HardwareId == hc.Id);
                float? target = null;
                bool failsafe = false;

                if (cfg is { Enabled: true })
                {
                    float? raw = cfg.CurveId is null
                        ? cfg.ManualPercent
                        : curveValues.GetValueOrDefault(cfg.CurveId);
                    if (raw is null)
                    {
                        // Sensor/Kurve fehlt: sicherheitshalber voll aufdrehen.
                        failsafe = true;
                        target = 100;
                    }
                    else
                    {
                        float v = raw.Value + (cfg.CurveId is null ? 0 : cfg.Offset);
                        target = Math.Clamp(Math.Max(v, cfg.MinPercent), 0, 100);
                    }
                    Apply(hc, target.Value);
                }
                else if (_applied.Remove(hc.Id))
                {
                    hc.SetDefault();
                }

                controlStates[hc.Id] = new ControlState(hc.Percent, hc.Rpm, target, failsafe);
            }
        }

        var snap = new EngineSnapshot(sensors, curveValues, curveInputs, controlStates);
        Snapshot = snap;
        Updated?.Invoke(snap);
    }

    /// <summary>
    /// Alle angesteuerten Lüfter einer Hardware melden 0 RPM: Zugriff nach Zeitplan neu aufbauen,
    /// nach dem letzten erfolglosen Versuch den Nutzer informieren.
    /// </summary>
    private void CheckWatchdog()
    {
        if (Snapshot is not { } snap) return;
        var states = _hw.Controls
            .Where(c => snap.Controls.ContainsKey(c.Id))
            .Select(c => (c.HardwareName, snap.Controls[c.Id].Percent, snap.Controls[c.Id].Rpm));
        var (action, hardware) = _watchdog.Check(states, _sinceStart.Elapsed, DateTime.UtcNow);

        switch (action)
        {
            case WatchdogAction.Reinitialize:
                _hw.Reopen();
                lock (SyncRoot)
                {
                    // Neue Steuerungsobjekte: beim nächsten Tick sofort wieder alle Werte setzen.
                    _applied.Clear();
                    _appliedAt.Clear();
                    SyncControls();
                }
                Reinitialized?.Invoke(
                    $"Alle angesteuerten Lüfter von „{hardware}“ meldeten 0 RPM; Hardware neu initialisiert " +
                    $"(Versuch {_watchdog.Attempts} von {_watchdog.MaxAttempts}).");
                _wake.Set();
                break;
            case WatchdogAction.GiveUp:
                FanSensorsUnavailable?.Invoke(hardware!);
                break;
            case WatchdogAction.Recovered:
                FanSensorsRecovered?.Invoke(hardware!);
                break;
        }
    }

    private void Apply(HwControl hc, float target)
    {
        var now = DateTime.UtcNow;
        bool changed = !_applied.TryGetValue(hc.Id, out var prev) || Math.Abs(prev - target) >= 0.5f;
        // Regelmäßig erneut setzen, falls Firmware den Wert zurücksetzt.
        bool stale = !_appliedAt.TryGetValue(hc.Id, out var at) || (now - at).TotalSeconds > 10;
        if (!changed && !stale) return;
        hc.SetPercent(target);
        _applied[hc.Id] = target;
        _appliedAt[hc.Id] = now;
    }

    private void RestoreDefaults()
    {
        foreach (var hc in _hw.Controls)
        {
            if (!_applied.ContainsKey(hc.Id)) continue;
            try { hc.SetDefault(); } catch { /* best effort */ }
        }
        _applied.Clear();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _wake.Set();
        _thread?.Join(TimeSpan.FromSeconds(5));
        Status = EngineStatus.Stopped;
    }

    public void Dispose()
    {
        Stop();
        _hw.Dispose();
        _wake.Dispose();
    }

    private sealed class TickContext(
        FanEngine engine,
        Dictionary<string, float?> sensors,
        Dictionary<string, float?> results,
        double dt) : ICurveContext
    {
        private readonly HashSet<string> _inProgress = [];

        public double DeltaSeconds => dt;

        public float? GetSensorValue(string sensorId) => sensors.GetValueOrDefault(sensorId);

        public float? GetCurveValue(string curveId)
        {
            if (results.TryGetValue(curveId, out var cached)) return cached;
            if (!_inProgress.Add(curveId)) return null; // Zyklus
            var curve = engine.Config.Curves.FirstOrDefault(c => c.Id == curveId);
            float? v = curve?.Compute(this);
            _inProgress.Remove(curveId);
            results[curveId] = v;
            return v;
        }
    }
}
