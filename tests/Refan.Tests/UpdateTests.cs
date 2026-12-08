using Refan.Core.Updates;
using Xunit;

namespace Refan.Tests;

public class UpdateTests
{
    private const string Base = "https://github.com/TangoCash/ReFan";

    private static string Json(string tag, bool prerelease = false, string? assetUrl = null, string digest = "") => $$"""
        {
          "tag_name": "{{tag}}", "draft": false, "prerelease": {{(prerelease ? "true" : "false")}},
          "html_url": "{{Base}}/releases/tag/{{tag}}", "body": "Notizen",
          "assets": [
            { "name": "ReFan-1.2.3-win-x64.exe.sig", "browser_download_url": "{{Base}}/x.sig", "size": 1 },
            { "name": "Quellcode.zip", "browser_download_url": "{{Base}}/archive/x.zip", "size": 1 },
            { "name": "ReFan.exe", "size": 6000000, "digest": "{{digest}}",
              "browser_download_url": "{{assetUrl ?? Base + "/releases/download/" + tag + "/ReFan.exe"}}" }
          ]
        }
        """;

    [Theory]
    [InlineData("v1.2.3", true)]
    [InlineData("1.2.3", true)]
    [InlineData("v1.2", false)]
    [InlineData("v1.2.3-beta1", false)]
    [InlineData("v1.2.3;x", false)]
    [InlineData(null, false)]
    public void TagParsing(string? tag, bool ok) => Assert.Equal(ok, ReleaseParser.TryParseTag(tag, out _));

    [Fact]
    public void ComparesIgnoringRevision()
    {
        Assert.True(ReleaseParser.IsNewer(new Version(0, 3, 0), new Version(0, 2, 0, 0)));
        Assert.False(ReleaseParser.IsNewer(new Version(0, 2, 0), new Version(0, 2, 0, 0)));
        Assert.False(ReleaseParser.IsNewer(new Version(0, 1, 9), new Version(0, 2, 0, 0)));
        Assert.True(ReleaseParser.IsNewer(new Version(0, 10, 0), new Version(0, 9, 0, 0)));
    }

    [Fact]
    public void ParsesReleaseAndPicksExe()
    {
        string sha = new('a', 64);
        var r = ReleaseParser.Parse(Json("v1.2.3", digest: "sha256:" + sha.ToUpperInvariant()))!;
        Assert.Equal(new Version(1, 2, 3), r.Version);
        Assert.Equal("ReFan.exe", r.AssetName);
        Assert.Equal(6000000, r.AssetSize);
        Assert.Equal(sha, r.AssetSha256);
        Assert.StartsWith(Base, r.PageUrl);
    }

    [Fact]
    public void IgnoresPrereleaseAndForeignUrls()
    {
        Assert.Null(ReleaseParser.Parse(Json("v1.2.3", prerelease: true)));
        var r = ReleaseParser.Parse(Json("v1.2.3", assetUrl: "https://evil.example/ReFan.exe"))!;
        Assert.Null(r.AssetUrl);
        Assert.Null(r.AssetSha256);
    }
}
