namespace NuGetDoctor.Services;

/// <summary>
/// Compares NuGet / SemVer version strings (e.g., "8.0.1", "10.0.0-rc.1", "1.2.3.4").
/// Stable releases are ranked higher than prereleases of the same numeric version.
/// </summary>
public sealed class SemVerComparer : IComparer<string?>
{
    public static SemVerComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (string.Equals(x, y, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (string.IsNullOrWhiteSpace(x))
        {
            return -1;
        }

        if (string.IsNullOrWhiteSpace(y))
        {
            return 1;
        }

        var parsedX = TryParse(x);
        var parsedY = TryParse(y);

        if (parsedX is null && parsedY is null)
        {
            return StringComparer.OrdinalIgnoreCase.Compare(x, y);
        }

        if (parsedX is null)
        {
            return -1;
        }

        if (parsedY is null)
        {
            return 1;
        }

        var maxLen = Math.Max(parsedX.Numbers.Length, parsedY.Numbers.Length);
        for (var i = 0; i < maxLen; i++)
        {
            var left = i < parsedX.Numbers.Length ? parsedX.Numbers[i] : 0;
            var right = i < parsedY.Numbers.Length ? parsedY.Numbers[i] : 0;
            if (left != right)
            {
                return left.CompareTo(right);
            }
        }

        // Stable release > prerelease (e.g., 1.0.0 > 1.0.0-rc.1)
        var xHasPre = !string.IsNullOrEmpty(parsedX.Prerelease);
        var yHasPre = !string.IsNullOrEmpty(parsedY.Prerelease);

        if (!xHasPre && !yHasPre)
        {
            return 0;
        }

        if (!xHasPre)
        {
            return 1;
        }

        if (!yHasPre)
        {
            return -1;
        }

        return ComparePrerelease(parsedX.Prerelease!, parsedY.Prerelease!);
    }

    /// <summary>
    /// Picks the highest semantic version from a sequence of version strings.
    /// </summary>
    public static string PickHighest(IEnumerable<string> versions)
    {
        return versions
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .OrderByDescending(v => v, Instance)
            .First();
    }

    private static int ComparePrerelease(string left, string right)
    {
        var leftParts = left.Split('.');
        var rightParts = right.Split('.');
        var maxLen = Math.Max(leftParts.Length, rightParts.Length);

        for (var i = 0; i < maxLen; i++)
        {
            if (i >= leftParts.Length)
            {
                return -1;
            }

            if (i >= rightParts.Length)
            {
                return 1;
            }

            var leftIsNum = int.TryParse(leftParts[i], out var leftNum);
            var rightIsNum = int.TryParse(rightParts[i], out var rightNum);

            if (leftIsNum && rightIsNum)
            {
                if (leftNum != rightNum)
                {
                    return leftNum.CompareTo(rightNum);
                }
            }
            else if (leftIsNum != rightIsNum)
            {
                // SemVer spec: numeric identifiers have lower precedence than non-numeric.
                return leftIsNum ? -1 : 1;
            }
            else
            {
                var cmp = StringComparer.OrdinalIgnoreCase.Compare(leftParts[i], rightParts[i]);
                if (cmp != 0)
                {
                    return cmp;
                }
            }
        }

        return 0;
    }

    private static ParsedVersion? TryParse(string raw)
    {
        var trimmed = raw.Trim();

        // Strip build metadata (+...)
        var plusIdx = trimmed.IndexOf('+');
        if (plusIdx >= 0)
        {
            trimmed = trimmed[..plusIdx];
        }

        // Split prerelease (-...)
        string? prerelease = null;
        var dashIdx = trimmed.IndexOf('-');
        if (dashIdx >= 0)
        {
            prerelease = trimmed[(dashIdx + 1)..];
            trimmed = trimmed[..dashIdx];
        }

        var parts = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Length > 4)
        {
            return null;
        }

        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out var num) || num < 0)
            {
                return null;
            }

            numbers[i] = num;
        }

        return new ParsedVersion(numbers, prerelease);
    }

    private sealed record ParsedVersion(int[] Numbers, string? Prerelease);
}
