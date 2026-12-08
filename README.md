# ReFan

Lüftersteuerung und Sensoranzeige für Windows (.NET 10, WPF). Für die Hardware wird
[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) genutzt.

## Voraussetzungen

- .NET 10 SDK
- **Administratorrechte**, sonst sind Mainboard-Lüfter nicht lesbar und nicht steuerbar.
- **PawnIO-Treiber** (https://pawnio.eu/): Seit Version 0.9.5 braucht LibreHardwareMonitor ihn für Mainboard- und CPU-Zugriff. Er wird separat installiert.

## Starten

```powershell
dotnet run --project src/Refan.App                 # echte Hardware
dotnet run --project src/Refan.App -- --simulate   # simulierte Hardware, ohne Admin
dotnet test                                        # Tests für Core-Logik
```

`--minimized` startet direkt im Infobereich, `--flyout` öffnet das Tray-Flyout.

### Als einzelne Exe veröffentlichen

```powershell
dotnet publish src/Refan.App -p:PublishProfile=SingleExe
```

Das Ergebnis ist `publish/ReFan.exe` (eine Datei, ca. 6 MB). Auf dem Zielrechner muss die
**.NET 10 Desktop Runtime (x64)** installiert sein.

## Funktionen

- **Steuerungen**: pro Lüfter/Pumpe ein/aus (aus = BIOS steuert), manueller Wert oder Kurve, Minimum-%, Offset, umbenennen, ausblenden.
- **Kurven**:
  - *Graph*: Temperatur → %, mit ziehbaren Punkten, Hysterese und Reaktionszeit (Glättung; große Anstiege wirken sofort)
  - *Flach*: fester Wert
  - *Mix*: Max/Min/Durchschnitt/Summe mehrerer Kurven
- **Sensoren**: Temperaturen, Lüfter-RPM und Auslastung, jeweils mit Min/Max seit dem Start.
- **Sicherheit**: Fällt ein Sensor aus, läuft der Lüfter mit 100 %. Beim Beenden gehen alle Lüfter zurück an das BIOS. Es läuft immer nur eine Instanz.
- **Profile** (Leise / Normal / Max und eigene): speichern den Zustand aller Steuerungen. Änderungen landen automatisch im aktiven Profil. Umschalten geht über die Kopfzeile, das Tray-Flyout oder das Tray-Menü.
- **Tray-Flyout**: Ein Linksklick aufs Tray-Icon zeigt die wichtigsten Temperaturen, die Lüfter und die Profilknöpfe. Ein Rechtsklick öffnet das Menü. Das Schließen des Hauptfensters minimiert in den Infobereich (abschaltbar).
- **Auto-Update**: 20 s nach dem Start und danach alle 12 Stunden fragt ReFan das neueste stabile GitHub-Release ab (`/releases/latest`, Vorabversionen werden ignoriert). Bei einer neueren Version erscheinen ein Banner und ein Tray-Hinweis. „Jetzt aktualisieren“ lädt `ReFan.exe` aus dem Release, prüft Größe und SHA-256, ersetzt die laufende Exe (die alte wird zu `*.old` und beim nächsten Start gelöscht) und startet neu. Abschalten und manuell prüfen geht in den Einstellungen. Ein normaler Build (`dotnet run`) öffnet nur die Download-Seite.
- **Installation**: Wird die Single-File-Exe von woanders gestartet (z. B. aus Downloads), kopiert sie sich nach `C:\Program Files\ReFan\ReFan.exe` (UAC-Abfrage), legt eine Desktop-Verknüpfung „ReFan“ (`--minimized`, „Als Administrator ausführen“) an, sofern keine existiert, und startet die installierte Version. Eine ältere installierte Version wird ersetzt, eine gleiche oder neuere einfach gestartet. Mit `--portable` läuft die Exe ohne Installation; bricht man die UAC-Abfrage ab, ebenfalls.
- **Autostart**: „Mit Windows starten (als Administrator)“ in den Einstellungen legt die Aufgabe „ReFan“ in der Windows-Aufgabenplanung an (bei Anmeldung, höchste Privilegien, `--minimized`). So startet ReFan ohne UAC-Dialog mit Adminrechten.
- **Logo**: als Vektor gezeichnet (`Services/Logo.cs`). Die Exe-Icon-Datei entsteht mit `ReFan.exe --export-icon Assets/refan.ico`.

Die Konfiguration liegt in `%APPDATA%\Refan\config.json`. Im Simulationsmodus wird `config.sim.json` verwendet.

## Aufbau

- `src/Refan.Core`: Hardware-Abstraktion (`IHardwareProvider`, LHM + Simulation), Kurven, Konfiguration und `FanEngine` (eigener Thread, liefert unveränderliche Snapshots ans UI)
- `src/Refan.App`: WPF-Oberfläche (MVVM ohne Fremdbibliotheken), Theme, `CurveGraph`-Control, Tray
- `tests/Refan.Tests`: xUnit-Tests für Interpolation, Hysterese, Failsafe, Mix-Zyklen und Config-Roundtrip
