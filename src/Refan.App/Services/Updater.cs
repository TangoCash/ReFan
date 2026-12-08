using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using Refan.Core.Updates;

namespace Refan.App.Services;

/// <summary>
/// Prüft über die GitHub-API auf neuere Releases und tauscht die laufende Exe aus.
/// Eine laufende Exe darf unter Windows umbenannt werden: alte → *.old, neue an ihren Platz.
/// </summary>
public static class Updater
{
    public static Version CurrentVersion { get; } =
        ReleaseParser.Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    // Nach CurrentVersion: statische Felder werden in Deklarationsreihenfolge initialisiert.
    private static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// Nur eine Single-File-Exe kann sich selbst ersetzen (nicht dotnet run / bin-Ordner):
    /// ein normaler Build hat Refan.dll neben der Exe, die Single-File-Exe nicht.
    /// </summary>
    public static bool CanSelfUpdate =>
        Environment.ProcessPath is { } exe
        && Path.GetFileName(exe).EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && !Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.Combine(AppContext.BaseDirectory, "Refan.dll"));

    private static string ExePath => Environment.ProcessPath!;
    private static string OldPath => ExePath + ".old";
    private static string TempPath => ExePath + ".download";

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        // GitHub verlangt einen User-Agent; bewusst nur Produkt und Version.
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ReFan-Updater", CurrentVersion.ToString()));
        return c;
    }

    /// <summary>Neueres Release oder null. Wirft bei Netzwerkfehlern.</summary>
    public static async Task<ReleaseInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, ReleaseParser.LatestReleaseApi);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var res = await Http.SendAsync(req, ct);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // noch kein Release
        res.EnsureSuccessStatusCode();
        var release = ReleaseParser.Parse(await res.Content.ReadAsStringAsync(ct));
        return release is not null && ReleaseParser.IsNewer(release.Version, CurrentVersion) ? release : null;
    }

    /// <summary>Lädt die neue Exe neben die alte, prüft Größe/SHA-256 und tauscht sie aus.</summary>
    public static async Task InstallAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (!CanSelfUpdate) throw new InvalidOperationException("Diese Version kann sich nicht selbst aktualisieren.");
        if (release.AssetUrl is null) throw new InvalidOperationException("Das Release enthält keine Exe.");

        try
        {
            using (var res = await Http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? release.AssetSize;
                await using var src = await res.Content.ReadAsStreamAsync(ct);
                await using var dst = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }

            var info = new FileInfo(TempPath);
            if (release.AssetSize > 0 && info.Length != release.AssetSize)
                throw new InvalidDataException("Download unvollständig.");
            if (release.AssetSha256 is { } expected)
            {
                await using var fs = File.OpenRead(TempPath);
                string actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct));
                if (actual != expected) throw new InvalidDataException("Prüfsumme der Exe stimmt nicht.");
            }

            File.Move(ExePath, OldPath, overwrite: true);
            try
            {
                File.Move(TempPath, ExePath);
            }
            catch
            {
                File.Move(OldPath, ExePath); // Zurückrollen
                throw;
            }
        }
        finally
        {
            TryDelete(TempPath);
        }
    }

    /// <summary>Startet die (neue) Exe; sie wartet, bis dieser Prozess beendet ist.</summary>
    public static void StartNewInstance(string extraArgs)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = ExePath,
            Arguments = $"--updated --wait-pid {Environment.ProcessId} {extraArgs}".Trim(),
            UseShellExecute = false,
        });
    }

    /// <summary>Beim Start: Reste eines früheren Updates entfernen.</summary>
    public static void CleanupLeftovers()
    {
        if (Environment.ProcessPath is null) return;
        TryDelete(OldPath);
        TryDelete(TempPath);
    }

    public static void OpenUrl(string url)
    {
        if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* beim nächsten Start erneut */ }
    }
}
