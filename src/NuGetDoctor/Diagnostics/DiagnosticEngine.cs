using NuGetDoctor.Models;

namespace NuGetDoctor.Diagnostics;

/// <summary>
/// Runs all registered diagnostic checks against a <see cref="SolutionSnapshot"/>
/// and compiles a structured <see cref="DiagnosticReport"/>.
/// </summary>
public sealed class DiagnosticEngine
{
    private readonly IReadOnlyList<IDiagnosticCheck> _checks;

    public DiagnosticEngine(IEnumerable<IDiagnosticCheck>? checks = null)
    {
        _checks = checks?.ToList() ?? CreateDefaultChecks();
    }

    public static IReadOnlyList<IDiagnosticCheck> CreateDefaultChecks() =>
    [
        new VersionDriftCheck(),
        new DuplicatePackageReferenceCheck(),
        new CentralPackageManagementCheck(),
        new TargetFrameworkCheck(),
        new ProjectHygieneCheck(),
        new UnusedCentralPackageCheck(),
        new PrereleasePackageCheck(),
        new FloatingVersionCheck(),
        new OutdatedPackageCheck(),
        new DeprecatedPackageCheck(),
        new KnownVulnerabilityCheck()
    ];

    public DiagnosticReport Analyze(SolutionSnapshot snapshot, NuGetDoctorConfig? config = null)
    {
        var ignoredCodes = (config?.IgnoreDiagnostics ?? [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var ignoredPackages = config?.IgnorePackages ?? [];

        var issues = _checks
            .Where(check => !ignoredCodes.Contains(check.Code))
            .SelectMany(check => check.Analyze(snapshot))
            .Where(issue => !IsIgnoredPackageIssue(issue, ignoredPackages))
            .OrderByDescending(i => i.Severity)
            .ThenBy(i => i.Code, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var allPackages = snapshot.Projects.SelectMany(p => p.Packages).ToList();
        var uniqueCount = allPackages
            .Select(p => p.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        return new DiagnosticReport(
            RootDirectory: snapshot.RootDirectory,
            TimestampUtc: DateTimeOffset.UtcNow,
            ProjectCount: snapshot.Projects.Count,
            TotalPackageReferences: allPackages.Count,
            UniquePackageCount: uniqueCount,
            UsesCentralPackageManagement: snapshot.CentralPackageManagement?.IsEnabled == true,
            Issues: issues);
    }

    private static bool IsIgnoredPackageIssue(DiagnosticIssue issue, IReadOnlyList<string> ignoredPackages)
    {
        if (ignoredPackages.Count == 0)
        {
            return false;
        }

        foreach (var pattern in ignoredPackages)
        {
            var trimmed = pattern.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            // Support simple prefix wildcard (e.g., "MyCompany.*") or exact quoted package name.
            if (trimmed.EndsWith('*'))
            {
                var prefix = trimmed[..^1];
                if (issue.Title.Contains($"'{prefix}", StringComparison.OrdinalIgnoreCase)
                    || issue.Message.Contains($"'{prefix}", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (issue.Title.Contains($"'{trimmed}'", StringComparison.OrdinalIgnoreCase)
                     || issue.Message.Contains($"'{trimmed}'", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
