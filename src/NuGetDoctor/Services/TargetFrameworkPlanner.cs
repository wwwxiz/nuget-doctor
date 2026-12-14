using NuGetDoctor.Models;

namespace NuGetDoctor.Services;

/// <summary>
/// Outcome of comparing single-target projects' frameworks across a solution.
/// </summary>
/// <param name="Target">The framework the solution should converge on.</param>
/// <param name="IsTie">True when no framework has a strict majority (the newest was chosen).</param>
/// <param name="Groups">Frameworks with their projects, target first, then by project count.</param>
/// <param name="Outliers">Single-target projects not on <paramref name="Target"/>, sorted by name.</param>
public sealed record TargetFrameworkPlan(
    string Target,
    bool IsTie,
    IReadOnlyList<IGrouping<string, ProjectInfo>> Groups,
    IReadOnlyList<ProjectInfo> Outliers);

/// <summary>
/// Picks the target framework a solution should align on. Shared by ND004 and <c>align-tfm</c>
/// so the diagnostic and the fixer always agree.
/// </summary>
public static class TargetFrameworkPlanner
{
    /// <summary>
    /// Returns null when fewer than two distinct single-target frameworks exist.
    /// Multi-targeting projects are ignored.
    /// </summary>
    public static TargetFrameworkPlan? Plan(IEnumerable<ProjectInfo> projects)
    {
        // Most common framework wins; on a tie, prefer the newest framework.
        var groups = projects
            .Where(p => p.TargetFrameworks.Count == 1)
            .GroupBy(p => p.TargetFrameworks[0], StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => ParseFrameworkVersion(g.Key))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count < 2)
        {
            return null;
        }

        var target = groups[0];
        var outliers = groups
            .Skip(1)
            .SelectMany(g => g)
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new TargetFrameworkPlan(
            Target: target.Key,
            IsTie: groups[1].Count() == target.Count(),
            Groups: groups,
            Outliers: outliers);
    }

    /// <summary>
    /// Extracts a comparable version from a TFM such as "net10.0" or "netcoreapp3.1".
    /// Unknown or non-.NET (Core) monikers such as "netstandard2.0" sort lowest.
    /// </summary>
    public static Version ParseFrameworkVersion(string tfm)
    {
        var value = tfm.ToLowerInvariant();

        // Strip an OS suffix such as "net10.0-windows".
        var dash = value.IndexOf('-');
        if (dash >= 0)
        {
            value = value[..dash];
        }

        string? numeric = value.StartsWith("netcoreapp", StringComparison.Ordinal)
            ? value["netcoreapp".Length..]
            : value.StartsWith("net", StringComparison.Ordinal) && value.Contains('.')
                ? value["net".Length..]
                : null;

        return numeric is not null && Version.TryParse(numeric, out var version)
            ? version
            : new Version(0, 0);
    }
}
