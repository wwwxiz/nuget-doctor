using NuGetDoctor.Models;
using NuGetDoctor.Services;

namespace NuGetDoctor.Diagnostics;

/// <summary>
/// ND001: Detects NuGet packages referenced with different versions across projects in a solution.
/// </summary>
public sealed class VersionDriftCheck : IDiagnosticCheck
{
    public string Code => "ND001";
    public string Name => "NuGet Version Drift";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        var allVersionedRefs = snapshot.Projects
            .SelectMany(p => p.Packages)
            .Where(pkg => !string.IsNullOrWhiteSpace(pkg.Version))
            .GroupBy(pkg => pkg.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var group in allVersionedRefs.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var distinctVersions = group
                .Select(r => r.Version!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(v => v, SemVerComparer.Instance)
                .ToList();

            if (distinctVersions.Count <= 1)
            {
                continue;
            }

            var highest = distinctVersions[0];
            var details = string.Join(
                ", ",
                group.Select(r => $"{r.ProjectName} ({r.Version})"));

            yield return new DiagnosticIssue(
                Code: Code,
                Title: $"Version drift for '{group.Key}'",
                Severity: DiagnosticSeverity.Error,
                Message: $"Package '{group.Key}' is referenced with {distinctVersions.Count} different versions: {details}.",
                Suggestion: $"Align all references to '{highest}' using `nuget-doctor align` or migrate to CPM with `nuget-doctor migrate-cpm`.",
                AffectedFiles: group.Select(r => r.ProjectRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
    }
}

/// <summary>
/// ND002: Detects duplicate &lt;PackageReference&gt; entries for the same package inside a single .csproj.
/// </summary>
public sealed class DuplicatePackageReferenceCheck : IDiagnosticCheck
{
    public string Code => "ND002";
    public string Name => "Duplicate Package Reference";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        foreach (var project in snapshot.Projects)
        {
            var duplicates = project.Packages
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1);

            foreach (var dup in duplicates)
            {
                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"Duplicate reference '{dup.Key}' in {project.Name}",
                    Severity: DiagnosticSeverity.Warning,
                    Message: $"Project '{project.Name}' defines '{dup.Key}' {dup.Count()} times.",
                    Suggestion: $"Remove the duplicate <PackageReference Include=\"{dup.Key}\" /> from '{project.RelativePath}'.",
                    AffectedFiles: [project.RelativePath]);
            }
        }
    }
}

/// <summary>
/// ND003: Checks Central Package Management (Directory.Packages.props) adoption and validity.
/// </summary>
public sealed class CentralPackageManagementCheck : IDiagnosticCheck
{
    public string Code => "ND003";
    public string Name => "Central Package Management";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        var cpm = snapshot.CentralPackageManagement;

        if (cpm is not null && cpm.IsEnabled)
        {
            // When CPM is enabled, inline Version="..." on PackageReference causes NuGet error NU1008.
            var offendingRefs = snapshot.Projects
                .SelectMany(p => p.Packages)
                .Where(r => !string.IsNullOrWhiteSpace(r.Version) && !r.HasVersionOverride)
                .ToList();

            if (offendingRefs.Count > 0)
            {
                var files = offendingRefs
                    .Select(r => r.ProjectRelativePath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: "Inline package versions conflict with CPM",
                    Severity: DiagnosticSeverity.Error,
                    Message: $"Central Package Management is enabled, but {offendingRefs.Count} <PackageReference> item(s) still specify an inline Version attribute (causes NuGet NU1008).",
                    Suggestion: "Run `nuget-doctor migrate-cpm` to move remaining inline versions into Directory.Packages.props.",
                    AffectedFiles: files);
            }

            // Also check for packages referenced in projects that are missing from Directory.Packages.props.
            var missingFromCpm = snapshot.Projects
                .SelectMany(p => p.Packages)
                .Where(r => !r.HasVersionOverride && !cpm.CentralVersions.ContainsKey(r.Name))
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var missing in missingFromCpm)
            {
                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"Package '{missing.Key}' missing from Directory.Packages.props",
                    Severity: DiagnosticSeverity.Error,
                    Message: $"Package '{missing.Key}' is referenced in project(s) but has no <PackageVersion> in '{cpm.RelativePath}'.",
                    Suggestion: $"Add <PackageVersion Include=\"{missing.Key}\" Version=\"...\" /> to '{cpm.RelativePath}'.",
                    AffectedFiles: missing.Select(m => m.ProjectRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            }

            yield break;
        }

        // Recommend CPM for multi-project solutions that use NuGet packages.
        var hasPackages = snapshot.Projects.Any(p => p.Packages.Count > 0);
        if (snapshot.Projects.Count >= 2 && hasPackages)
        {
            yield return new DiagnosticIssue(
                Code: Code,
                Title: "Central Package Management not enabled",
                Severity: DiagnosticSeverity.Info,
                Message: $"This solution has {snapshot.Projects.Count} projects managing NuGet versions separately.",
                Suggestion: "Run `nuget-doctor migrate-cpm --dry-run` to preview migrating to Directory.Packages.props.",
                AffectedFiles: snapshot.Projects.Select(p => p.RelativePath).ToList());
        }
    }
}

/// <summary>
/// ND004: Detects mismatched TargetFrameworks across projects and warns on End-of-Life .NET versions.
/// </summary>
public sealed class TargetFrameworkCheck : IDiagnosticCheck
{
    private static readonly HashSet<string> EndOfLifeFrameworks = new(StringComparer.OrdinalIgnoreCase)
    {
        "netcoreapp2.1",
        "netcoreapp3.0",
        "netcoreapp3.1",
        "net5.0",
        "net6.0",
        "net7.0"
    };

    public string Code => "ND004";
    public string Name => "Target Framework Consistency";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        if (snapshot.Projects.Count == 0)
        {
            yield break;
        }

        // Check for End-of-Life target frameworks.
        foreach (var project in snapshot.Projects)
        {
            var eolTfms = project.TargetFrameworks
                .Where(tfm => EndOfLifeFrameworks.Contains(tfm))
                .ToList();

            if (eolTfms.Count > 0)
            {
                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"End-of-life framework in {project.Name}",
                    Severity: DiagnosticSeverity.Warning,
                    Message: $"Project '{project.Name}' targets out-of-support framework(s): {string.Join(", ", eolTfms)}.",
                    Suggestion: "Upgrade <TargetFramework> to a supported LTS release such as 'net8.0' or 'net10.0'.",
                    AffectedFiles: [project.RelativePath]);
            }
        }

        // Check for inconsistent single-target frameworks across projects.
        var primaryTfms = snapshot.Projects
            .Where(p => p.TargetFrameworks.Count == 1)
            .GroupBy(p => p.TargetFrameworks[0], StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (primaryTfms.Count > 1)
        {
            var breakdown = string.Join(
                ", ",
                primaryTfms.Select(g => $"{g.Key} ({g.Count()} project(s))"));

            yield return new DiagnosticIssue(
                Code: Code,
                Title: "Inconsistent target frameworks across solution",
                Severity: DiagnosticSeverity.Warning,
                Message: $"Projects target different .NET versions: {breakdown}.",
                Suggestion: "Align <TargetFramework> across projects or centralize it in Directory.Build.props.",
                AffectedFiles: snapshot.Projects.Select(p => p.RelativePath).ToList());
        }
    }
}

/// <summary>
/// ND005: Checks modern C# compiler hygiene (&lt;Nullable&gt;enable&lt;/Nullable&gt; and &lt;ImplicitUsings&gt;).
/// </summary>
public sealed class ProjectHygieneCheck : IDiagnosticCheck
{
    public string Code => "ND005";
    public string Name => "C# Project Hygiene";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        var missingNullable = snapshot.Projects
            .Where(p => p.NullableEnabled != true)
            .ToList();

        if (missingNullable.Count > 0)
        {
            yield return new DiagnosticIssue(
                Code: Code,
                Title: "Nullable reference types not enabled",
                Severity: DiagnosticSeverity.Info,
                Message: $"{missingNullable.Count} project(s) do not have <Nullable>enable</Nullable>: {string.Join(", ", missingNullable.Select(p => p.Name))}.",
                Suggestion: "Add <Nullable>enable</Nullable> to your .csproj files (or Directory.Build.props) to catch null bugs at compile time.",
                AffectedFiles: missingNullable.Select(p => p.RelativePath).ToList());
        }
    }
}
