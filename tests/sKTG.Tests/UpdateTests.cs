using sKTG.Core.Storage;
using sKTG.Core.Updates;
using Xunit;

namespace sKTG.Tests;

public class UpdateTests
{
    [Theory]
    [InlineData("26.2.0", 26, 2, 0)]
    [InlineData("v26.2.0", 26, 2, 0)]
    [InlineData("V26.10.3", 26, 10, 3)]
    [InlineData("26.2", 26, 2, 0)]
    [InlineData("v26.2.0-rc.1", 26, 2, 0)]
    [InlineData("26.2.0+abcdef", 26, 2, 0)]
    public void Version_ParsesValidTags(string text, int major, int minor, int patch)
    {
        Assert.True(UpdateVersion.TryParse(text, out var version));
        Assert.Equal(new UpdateVersion(major, minor, patch), version);
        Assert.Equal($"{major}.{minor}.{patch}", version.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("abc")]
    [InlineData("26")]
    [InlineData("26.")]
    [InlineData("26..1")]
    [InlineData("26.1.2.3")]
    [InlineData("-26.1.2")]
    public void Version_RejectsMalformedTags(string? text)
    {
        Assert.False(UpdateVersion.TryParse(text, out _));
    }

    [Fact]
    public void Version_OrdersNumerically()
    {
        Assert.True(UpdateVersion.Parse("26.2.0") > UpdateVersion.Parse("26.1.2"));
        Assert.True(UpdateVersion.Parse("26.10.0") > UpdateVersion.Parse("26.9.9"));
        Assert.True(UpdateVersion.Parse("v27.0.0") > UpdateVersion.Parse("26.99.99"));
        Assert.False(UpdateVersion.Parse("26.1.2") > UpdateVersion.Parse("26.1.2"));
        Assert.True(UpdateVersion.Parse("26.1.2") >= UpdateVersion.Parse("26.1.2"));
    }

    [Fact]
    public void Sha256Sums_FindsMatchingInstaller()
    {
        string hash = new string('a', 64);
        string other = new string('b', 64);
        string sums = $"{other}  other.exe\r\n{hash}  sKTG-Setup-26.2.0.exe\r\n";
        Assert.Equal(hash, Sha256Sums.FindHash(sums, "sKTG-Setup-26.2.0.exe"));
        Assert.Equal(hash, Sha256Sums.FindHash(sums, "SKTG-SETUP-26.2.0.EXE"));
        Assert.Null(Sha256Sums.FindHash(sums, "missing.exe"));
    }

    [Fact]
    public void Sha256Sums_SupportsBinaryMarkerAndDotSlash()
    {
        string hash = new string('C', 64);
        string sums = $"{hash} *./sKTG-Setup-26.2.0.exe\n";
        Assert.Equal(hash.ToLowerInvariant(), Sha256Sums.FindHash(sums, "sKTG-Setup-26.2.0.exe"));
    }

    [Fact]
    public void Sha256Sums_IgnoresInvalidDigest()
    {
        string sums = "not-a-hash  sKTG-Setup-26.2.0.exe\n" + new string('z', 64) + "  other.exe\n";
        Assert.Null(Sha256Sums.FindHash(sums, "sKTG-Setup-26.2.0.exe"));
    }

    [Fact]
    public void ReleaseParser_SelectsInstallerAndChecksums()
    {
        const string json = """
        {
          "tag_name": "v26.2.0",
          "name": "sKTG 26.2.0",
          "html_url": "https://github.com/Kubowy123/sKTG/releases/tag/v26.2.0",
          "body": "Notes",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "SHA256SUMS", "browser_download_url": "https://github.com/Kubowy123/sKTG/releases/download/v26.2.0/SHA256SUMS", "size": 89 },
            { "name": "sKTG-Setup-26.2.0.exe", "browser_download_url": "https://github.com/Kubowy123/sKTG/releases/download/v26.2.0/sKTG-Setup-26.2.0.exe", "size": 60452527 }
          ]
        }
        """;

        var release = GitHubReleaseParser.Parse(json);
        Assert.NotNull(release);
        Assert.Equal("v26.2.0", release!.TagName);
        Assert.Equal("sKTG 26.2.0", release.Title);
        Assert.Equal("Notes", release.Notes);
        Assert.False(release.IsDraft);
        Assert.False(release.IsPrerelease);
        Assert.Equal("sKTG-Setup-26.2.0.exe", release.InstallerName);
        Assert.Equal("https://github.com/Kubowy123/sKTG/releases/download/v26.2.0/sKTG-Setup-26.2.0.exe", release.InstallerUrl);
        Assert.Equal(60452527, release.InstallerSize);
        Assert.Equal("https://github.com/Kubowy123/sKTG/releases/download/v26.2.0/SHA256SUMS", release.ChecksumsUrl);
    }

    [Fact]
    public void ReleaseParser_FallsBackToFirstInstallerAndRejectsNonHttps()
    {
        const string json = """
        {
          "tag_name": "v26.3.0",
          "name": "sKTG 26.3.0",
          "html_url": "https://github.com/Kubowy123/sKTG/releases/tag/v26.3.0",
          "draft": false,
          "prerelease": true,
          "assets": [
            { "name": "sKTG-Setup-26.3.0-rc1.exe", "browser_download_url": "https://example.com/rc.exe", "size": 10 },
            { "name": "sKTG-Setup-26.3.1.exe", "browser_download_url": "http://example.com/insecure.exe", "size": 20 },
            { "name": "sKTG-Setup-26.3.2.exe", "browser_download_url": "https://example.com/fallback.exe", "size": 30 },
            { "name": "SHA256SUMS", "browser_download_url": "http://example.com/SHA256SUMS" }
          ]
        }
        """;

        var release = GitHubReleaseParser.Parse(json);
        Assert.NotNull(release);
        Assert.True(release!.IsPrerelease);
        Assert.Equal("sKTG-Setup-26.3.0-rc1.exe", release.InstallerName);
        Assert.Equal("https://example.com/rc.exe", release.InstallerUrl);
        Assert.Equal(10, release.InstallerSize);
        Assert.Null(release.ChecksumsUrl);
    }

    [Fact]
    public void ReleaseParser_ReturnsNullForMalformedJson()
    {
        Assert.Null(GitHubReleaseParser.Parse(null));
        Assert.Null(GitHubReleaseParser.Parse("{ not json"));
        Assert.Null(GitHubReleaseParser.Parse("[]"));
        Assert.Null(GitHubReleaseParser.Parse("""{ "display_name": "x" }"""));
    }

    [Fact]
    public void AppSettings_AutoUpdateCheckDefaultsToFalse()
    {
        var settings = new AppSettings();
        settings.Normalize();
        Assert.False(settings.AutoUpdateCheck);
    }
}
