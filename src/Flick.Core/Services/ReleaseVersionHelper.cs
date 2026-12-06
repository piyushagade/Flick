namespace Flick.Core.Services;

public sealed record ReleaseAssetInfo(string Name, string DownloadUrl, long SizeBytes);

public sealed record ReleaseInfo(
    string TagName,
    string Title,
    string Body,
    string HtmlUrl,
    IReadOnlyList<ReleaseAssetInfo> Assets);

/// <summary>
/// Pure helper for parsing GitHub release tags, comparing versions, and selecting Windows update assets.
/// </summary>
public static class ReleaseVersionHelper
{
    public static bool TryParseVersion(string? raw, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            s = s[1..];
        }

        int suffixIdx = s.IndexOfAny(['-', '+']);
        if (suffixIdx >= 0)
        {
            s = s[..suffixIdx];
        }

        if (!Version.TryParse(s, out var parsed))
        {
            return false;
        }

        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    public static bool IsNewerVersion(string? candidateTag, Version currentVersion)
    {
        if (!TryParseVersion(candidateTag, out var candidate) || candidate is null)
        {
            return false;
        }

        var normalizedCurrent = new Version(
            Math.Max(0, currentVersion.Major),
            Math.Max(0, currentVersion.Minor),
            Math.Max(0, currentVersion.Build),
            Math.Max(0, currentVersion.Revision));

        return candidate > normalizedCurrent;
    }

    public static ReleaseAssetInfo? SelectBestAsset(IReadOnlyList<ReleaseAssetInfo> assets)
    {
        if (assets.Count == 0)
        {
            return null;
        }

        // 1. Prefer portable win-x64 zip archives.
        var winZip = assets.FirstOrDefault(a =>
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            (a.Name.Contains("win-x64", StringComparison.OrdinalIgnoreCase) ||
             a.Name.Contains("x64", StringComparison.OrdinalIgnoreCase)));
        if (winZip is not null) return winZip;

        // 2. Next prefer any zip archive.
        var anyZip = assets.FirstOrDefault(a =>
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (anyZip is not null) return anyZip;

        // 3. Next prefer an installer or standalone exe.
        var exe = assets.FirstOrDefault(a =>
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        return exe;
    }
}
