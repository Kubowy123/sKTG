using System.Text.Json;

namespace sKTG.Core.Updates;

/// <summary>The fields of a GitHub release that sKTG's updater needs.</summary>
public sealed record GitHubReleaseInfo(
    string TagName,
    string Title,
    string HtmlUrl,
    string? Notes,
    string? InstallerName,
    string? InstallerUrl,
    long InstallerSize,
    string? ChecksumsUrl,
    bool IsDraft,
    bool IsPrerelease);

public static class GitHubReleaseParser
{
    public const string InstallerPrefix = "sKTG-Setup-";
    public const string ChecksumsAssetName = "SHA256SUMS";

    /// <summary>Parses a GitHub "releases/latest" JSON payload. Returns null when the payload is malformed.</summary>
    public static GitHubReleaseInfo? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string tagName = GetString(root, "tag_name") ?? "";
            if (tagName.Length == 0) return null;

            string? expectedName = null;
            if (UpdateVersion.TryParse(tagName, out var version))
                expectedName = $"{InstallerPrefix}{version}.exe";

            string? exactName = null, exactUrl = null, fallbackName = null, fallbackUrl = null;
            long exactSize = 0, fallbackSize = 0;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object) continue;

                    string? name = GetString(asset, "name");
                    string? url = GetString(asset, "browser_download_url");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

                    if (string.Equals(name, ChecksumsAssetName, StringComparison.OrdinalIgnoreCase) &&
                        IsHttps(url))
                    {
                        checksumsUrl = url;
                        continue;
                    }

                    bool isInstaller =
                        name.StartsWith(InstallerPrefix, StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                    if (!isInstaller || !IsHttps(url)) continue;

                    long size = GetInt64(asset, "size");
                    if (expectedName is not null && string.Equals(name, expectedName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (exactUrl is null)
                        {
                            exactName = name;
                            exactUrl = url;
                            exactSize = size;
                        }
                    }
                    else if (fallbackUrl is null)
                    {
                        fallbackName = name;
                        fallbackUrl = url;
                        fallbackSize = size;
                    }
                }
            }

            return new GitHubReleaseInfo(
                TagName: tagName,
                Title: GetString(root, "name") ?? tagName,
                HtmlUrl: GetString(root, "html_url") ?? "",
                Notes: GetString(root, "body"),
                InstallerName: exactName ?? fallbackName,
                InstallerUrl: exactUrl ?? fallbackUrl,
                InstallerSize: exactUrl is not null ? exactSize : fallbackSize,
                ChecksumsUrl: checksumsUrl,
                IsDraft: GetBool(root, "draft"),
                IsPrerelease: GetBool(root, "prerelease"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsHttps(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool GetBool(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static long GetInt64(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number)) return Math.Max(0, number);
        return 0;
    }
}
