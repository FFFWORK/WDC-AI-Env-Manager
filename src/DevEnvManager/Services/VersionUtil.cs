using System.Globalization;
using System.Text.RegularExpressions;

namespace DevEnvManager.Services;

public static partial class VersionUtil
{
    [GeneratedRegex(@"(?<!\d)(\d+(?:\.\d+){1,3})(?!\d)")]
    private static partial Regex VersionRegex();

    public static string? ExtractVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = VersionRegex().Match(text);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static string? NormalizeDisplay(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var v = ExtractVersion(version) ?? version.Trim();
        var parts = v.Split('.');
        if (parts.Length >= 4)
        {
            var list = parts.ToList();
            while (list.Count > 2 && list[^1] == "0")
            {
                list.RemoveAt(list.Count - 1);
            }
            v = string.Join('.', list);
        }

        return v;
    }

    public static bool IsNewer(string? latest, string? current)
    {
        if (string.IsNullOrWhiteSpace(latest) || string.IsNullOrWhiteSpace(current))
        {
            return false;
        }

        var l = ParseParts(latest);
        var c = ParseParts(current);
        if (l is null || c is null) return false;

        var length = Math.Max(l.Length, c.Length);
        for (var i = 0; i < length; i++)
        {
            var lv = i < l.Length ? l[i] : 0;
            var cv = i < c.Length ? c[i] : 0;
            if (lv > cv) return true;
            if (lv < cv) return false;
        }

        return false;
    }

    private static int[]? ParseParts(string version)
    {
        var extracted = ExtractVersion(version) ?? version.Trim();
        var plus = extracted.IndexOf('+');
        if (plus >= 0) extracted = extracted[..plus];
        var parts = extracted.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var result = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out result[i]))
            {
                return null;
            }
        }

        return result;
    }
}
