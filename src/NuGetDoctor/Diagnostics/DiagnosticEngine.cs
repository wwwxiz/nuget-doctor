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
        new ProjectHygieneCheck()
    ];

    public DiagnosticReport Analyze(SolutionSnapshot snapshot)
    {
        var issues = _checks
            .SelectMany(check => check.Analyze(snapshot))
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
}
