using System.Globalization;

namespace sKTG.Core.Updates;

/// <summary>Three-part application version used to compare GitHub release tags.</summary>
public readonly record struct UpdateVersion(int Major, int Minor, int Patch) : IComparable<UpdateVersion>
{
    public static bool TryParse(string? text, out UpdateVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string s = text.Trim();
        if (s.Length > 1 && (s[0] == 'v' || s[0] == 'V')) s = s[1..];

        int suffix = s.IndexOfAny(new[] { '-', '+' });
        if (suffix >= 0) s = s[..suffix];

        string[] parts = s.Split('.');
        if (parts.Length is < 2 or > 3) return false;

        int[] numbers = new int[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0 ||
                !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) ||
                numbers[i] < 0)
            {
                return false;
            }
        }

        version = new UpdateVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public static UpdateVersion Parse(string? text) =>
        TryParse(text, out var value) ? value : throw new FormatException($"Invalid version: {text}");

    public int CompareTo(UpdateVersion other)
    {
        int result = Major.CompareTo(other.Major);
        if (result != 0) return result;
        result = Minor.CompareTo(other.Minor);
        if (result != 0) return result;
        return Patch.CompareTo(other.Patch);
    }

    public static bool operator >(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) > 0;
    public static bool operator <(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) < 0;
    public static bool operator >=(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) >= 0;
    public static bool operator <=(UpdateVersion left, UpdateVersion right) => left.CompareTo(right) <= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
