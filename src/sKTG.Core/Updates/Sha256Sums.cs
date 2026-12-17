namespace sKTG.Core.Updates;

/// <summary>Parses a GNU coreutils style SHA256SUMS file (used by GitHub release assets).</summary>
public static class Sha256Sums
{
    public static string? FindHash(string? content, string fileName)
    {
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(fileName)) return null;

        foreach (string rawLine in content.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            int separator = line.IndexOfAny(new[] { ' ', '\t' });
            if (separator <= 0) continue;

            string hash = line[..separator].Trim();
            if (hash.Length != 64 || !IsHex(hash)) continue;

            string name = line[separator..].Trim();
            if (name.StartsWith('*')) name = name[1..].TrimStart();
            if (name.StartsWith("./", StringComparison.Ordinal)) name = name[2..];

            if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
                return hash.ToLowerInvariant();
        }

        return null;
    }

    private static bool IsHex(string value)
    {
        foreach (char c in value)
        {
            if (!char.IsAsciiHexDigit(c)) return false;
        }
        return true;
    }
}
