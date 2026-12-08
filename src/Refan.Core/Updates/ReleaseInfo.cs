using System.Text.Json;
using System.Text.RegularExpressions;

namespace Refan.Core.Updates;

/// <summary>Ein GitHub-Release, soweit der Updater es braucht.</summary>
public sealed record ReleaseInfo(
    Version Version,
    string Tag,
    string PageUrl,
    string? AssetName,
    string? AssetUrl,
    long AssetSize,
    string? AssetSha256,
    string Notes);

public static partial class ReleaseParser
{
    public const string Repository = "TangoCash/ReFan";
    public const string LatestReleaseApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    /// <summary>Name der Exe in jedem Release.</summary>
    public const string AssetFileName = "ReFan.exe";
    private const string TrustedPrefix = "https://github.com/" + Repository + "/";

    [GeneratedRegex(@"^v?(\d+)\.(\d+)\.(\d+)$")]
    private static partial Regex TagRegex();

    [GeneratedRegex("^sha256:([0-9a-fA-F]{64})$")]
    private static partial Regex DigestRegex();

    /// <summary>Nur stabile Tags wie v1.2.3; Vorabversionen (v1.2.3-beta) werden ignoriert.</summary>
    public static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        var m = TagRegex().Match(tag ?? "");
        if (!m.Success) return false;
        try
        {
            version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>Vergleicht nur Major.Minor.Patch (Assembly-Versionen haben eine vierte Stelle).</summary>
    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>
    /// Liest die Antwort von /releases/latest. Null bei Entwürfen, Vorabversionen oder unbekanntem Tag.
    /// URLs werden nur übernommen, wenn sie auf dieses Repository zeigen.
    /// </summary>
    public static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        string? tag = Str(root, "tag_name");
        if (!TryParseTag(tag, out var version)) return null;

        string page = Str(root, "html_url") is { } p && IsTrusted(p) ? p : ReleasesPage;

        string? assetName = null, assetUrl = null, sha = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                string? name = Str(a, "name");
                string? url = Str(a, "browser_download_url");
                if (name is null || url is null || !IsTrusted(url)) continue;
                if (!name.Equals(AssetFileName, StringComparison.OrdinalIgnoreCase)) continue;
                assetName = name;
                assetUrl = url;
                size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long l) ? l : 0;
                var dm = DigestRegex().Match(Str(a, "digest") ?? "");
                sha = dm.Success ? dm.Groups[1].Value.ToLowerInvariant() : null;
                break;
            }
        }

        return new ReleaseInfo(version, tag!, page, assetName, assetUrl, size, sha, Str(root, "body") ?? "");
    }

    public static bool IsTrusted(string url) => url.StartsWith(TrustedPrefix, StringComparison.OrdinalIgnoreCase);

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
