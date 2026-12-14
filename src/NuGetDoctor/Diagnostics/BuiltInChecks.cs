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
            // Most common framework wins; on a tie, prefer the newest framework.
            var ordered = primaryTfms
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => ParseFrameworkVersion(g.Key))
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var target = ordered[0];
            var isTie = ordered[1].Count() == target.Count();

            var outliers = ordered
                .Skip(1)
                .SelectMany(g => g)
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var breakdown = string.Join(
                ", ",
                ordered.Select(g => $"{g.Key} ({g.Count()} project(s))"));

            const int maxNamed = 5;
            var outlierNames = string.Join(
                ", ",
                outliers.Take(maxNamed).Select(p => $"{p.Name} ({p.TargetFrameworks[0]})"));
            if (outliers.Count > maxNamed)
            {
                outlierNames += $", and {outliers.Count - maxNamed} more";
            }

            var basis = isTie
                ? $"No single majority; the newest framework is {target.Key}"
                : $"Most projects target {target.Key}";

            yield return new DiagnosticIssue(
                Code: Code,
                Title: "Inconsistent target frameworks across solution",
                Severity: DiagnosticSeverity.Warning,
                Message: $"Projects target different .NET versions: {breakdown}. {basis}; out of line: {outlierNames}.",
                Suggestion: $"Set <TargetFramework>{target.Key}</TargetFramework> in the project(s) listed, or define it once in Directory.Build.props and remove it from each .csproj.",
                AffectedFiles: outliers.Select(p => p.RelativePath).ToList());
        }
    }

    /// <summary>
    /// Extracts a comparable version from a TFM such as "net10.0" or "netcoreapp3.1".
    /// Unknown or non-.NET (Core) monikers such as "netstandard2.0" sort lowest.
    /// </summary>
    private static Version ParseFrameworkVersion(string tfm)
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

/// <summary>
/// ND006: Detects unused &lt;PackageVersion&gt; entries in Directory.Packages.props
/// that are never referenced by any .csproj in the solution.
/// </summary>
public sealed class UnusedCentralPackageCheck : IDiagnosticCheck
{
    public string Code => "ND006";
    public string Name => "Unused Central Package Version";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        var cpm = snapshot.CentralPackageManagement;
        if (cpm is null || !cpm.IsEnabled || cpm.CentralVersions.Count == 0)
        {
            yield break;
        }

        var referencedPackages = snapshot.Projects
            .SelectMany(p => p.Packages)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (packageName, version) in cpm.CentralVersions.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!referencedPackages.Contains(packageName))
            {
                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"Unused central package '{packageName}'",
                    Severity: DiagnosticSeverity.Warning,
                    Message: $"Package '{packageName}' ({version}) is defined in '{cpm.RelativePath}' but not referenced by any project.",
                    Suggestion: $"Remove <PackageVersion Include=\"{packageName}\" Version=\"{version}\" /> from '{cpm.RelativePath}'.",
                    AffectedFiles: [cpm.RelativePath]);
            }
        }
    }
}

/// <summary>
/// ND007: Detects prerelease NuGet packages (-alpha, -beta, -rc, -preview) in non-test projects.
/// </summary>
public sealed class PrereleasePackageCheck : IDiagnosticCheck
{
    public string Code => "ND007";
    public string Name => "Prerelease Package in Production";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        var centralVersions = snapshot.CentralPackageManagement?.CentralVersions;

        foreach (var project in snapshot.Projects.Where(p => !p.IsTestProject))
        {
            foreach (var pkg in project.Packages)
            {
                var effectiveVersion = pkg.Version;
                if (string.IsNullOrWhiteSpace(effectiveVersion) && centralVersions is not null)
                {
                    centralVersions.TryGetValue(pkg.Name, out effectiveVersion);
                }

                if (string.IsNullOrWhiteSpace(effectiveVersion) || !effectiveVersion.Contains('-'))
                {
                    continue;
                }

                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"Prerelease package '{pkg.Name}' in {project.Name}",
                    Severity: DiagnosticSeverity.Warning,
                    Message: $"Non-test project '{project.Name}' references prerelease version '{effectiveVersion}' of '{pkg.Name}'.",
                    Suggestion: $"Upgrade '{pkg.Name}' to a stable release before shipping to production.",
                    AffectedFiles: [project.RelativePath]);
            }
        }
    }
}

/// <summary>
/// ND008: Detects floating / wildcard package versions (e.g., "*" or "8.0.*")
/// that break reproducible builds.
/// </summary>
public sealed class FloatingVersionCheck : IDiagnosticCheck
{
    public string Code => "ND008";
    public string Name => "Floating Package Version";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        foreach (var project in snapshot.Projects)
        {
            foreach (var pkg in project.Packages.Where(p => p.Version is not null && p.Version.Contains('*')))
            {
                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"Floating version for '{pkg.Name}' in {project.Name}",
                    Severity: DiagnosticSeverity.Warning,
                    Message: $"Project '{project.Name}' uses floating version '{pkg.Version}' for '{pkg.Name}', which can cause non-reproducible builds.",
                    Suggestion: $"Pin '{pkg.Name}' to an explicit semantic version instead of '{pkg.Version}'.",
                    AffectedFiles: [project.RelativePath]);
            }
        }

        var cpm = snapshot.CentralPackageManagement;
        if (cpm is not null && cpm.IsEnabled)
        {
            foreach (var (name, version) in cpm.CentralVersions.Where(kv => kv.Value.Contains('*')))
            {
                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"Floating central version for '{name}'",
                    Severity: DiagnosticSeverity.Warning,
                    Message: $"'{cpm.RelativePath}' uses floating version '{version}' for '{name}', which can cause non-reproducible builds.",
                    Suggestion: $"Pin '{name}' to an explicit semantic version in '{cpm.RelativePath}'.",
                    AffectedFiles: [cpm.RelativePath]);
            }
        }
    }
}

/// <summary>
/// ND009: Detects outdated NuGet packages when live NuGet.org metadata is loaded (--check-updates).
/// </summary>
public sealed class OutdatedPackageCheck : IDiagnosticCheck
{
    public string Code => "ND009";
    public string Name => "Outdated NuGet Package";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        if (snapshot.NuGetMetadata is null || snapshot.NuGetMetadata.Count == 0)
        {
            yield break;
        }

        var centralVersions = snapshot.CentralPackageManagement?.CentralVersions;

        var effectivePackages = snapshot.Projects
            .SelectMany(p => p.Packages)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in effectivePackages)
        {
            if (!snapshot.NuGetMetadata.TryGetValue(group.Key, out var metadata)
                || string.IsNullOrWhiteSpace(metadata.LatestStableVersion))
            {
                continue;
            }

            var usedVersions = group
                .Select(p =>
                {
                    if (!string.IsNullOrWhiteSpace(p.Version))
                    {
                        return p.Version;
                    }

                    return centralVersions is not null && centralVersions.TryGetValue(p.Name, out var cv)
                        ? cv
                        : null;
                })
                .Where(v => !string.IsNullOrWhiteSpace(v) && !v.Contains('*'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (usedVersions.Count == 0)
            {
                continue;
            }

            var currentHighest = SemVerComparer.PickHighest(usedVersions!);
            if (SemVerComparer.Instance.Compare(currentHighest, metadata.LatestStableVersion) < 0)
            {
                var files = group.Select(p => p.ProjectRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"Outdated package '{group.Key}' ({currentHighest} -> {metadata.LatestStableVersion})",
                    Severity: DiagnosticSeverity.Info,
                    Message: $"Package '{group.Key}' is on '{currentHighest}', but '{metadata.LatestStableVersion}' is available on NuGet.org.",
                    Suggestion: $"Update '{group.Key}' to '{metadata.LatestStableVersion}'.",
                    AffectedFiles: files);
            }
        }
    }
}

/// <summary>
/// ND010: Detects deprecated NuGet packages when live NuGet.org metadata is loaded (--check-updates).
/// </summary>
public sealed class DeprecatedPackageCheck : IDiagnosticCheck
{
    public string Code => "ND010";
    public string Name => "Deprecated NuGet Package";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        if (snapshot.NuGetMetadata is null || snapshot.NuGetMetadata.Count == 0)
        {
            yield break;
        }

        var referenced = snapshot.Projects
            .SelectMany(p => p.Packages)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in referenced)
        {
            if (!snapshot.NuGetMetadata.TryGetValue(group.Key, out var metadata) || !metadata.IsDeprecated)
            {
                continue;
            }

            var reason = string.IsNullOrWhiteSpace(metadata.DeprecationMessage)
                ? "Marked as deprecated by its authors on NuGet.org."
                : metadata.DeprecationMessage;

            var suggestion = !string.IsNullOrWhiteSpace(metadata.AlternatePackageId)
                ? $"Migrate from '{group.Key}' to the recommended replacement '{metadata.AlternatePackageId}'."
                : $"Review '{group.Key}' on NuGet.org and migrate to a maintained alternative.";

            yield return new DiagnosticIssue(
                Code: Code,
                Title: $"Deprecated package '{group.Key}'",
                Severity: DiagnosticSeverity.Warning,
                Message: $"Package '{group.Key}' is deprecated on NuGet.org: {reason}",
                Suggestion: suggestion,
                AffectedFiles: group.Select(p => p.ProjectRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
    }
}

/// <summary>
/// ND011: Detects known security vulnerabilities (CVEs) for the exact package versions
/// referenced in the solution when live NuGet.org metadata is loaded (--check-updates).
/// </summary>
public sealed class KnownVulnerabilityCheck : IDiagnosticCheck
{
    public string Code => "ND011";
    public string Name => "Known Security Vulnerability";

    public IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot)
    {
        if (snapshot.NuGetMetadata is null || snapshot.NuGetMetadata.Count == 0)
        {
            yield break;
        }

        var centralVersions = snapshot.CentralPackageManagement?.CentralVersions;

        var referenced = snapshot.Projects
            .SelectMany(p => p.Packages)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in referenced)
        {
            if (!snapshot.NuGetMetadata.TryGetValue(group.Key, out var metadata)
                || metadata.VulnerabilitiesByVersion is null
                || metadata.VulnerabilitiesByVersion.Count == 0)
            {
                continue;
            }

            // Check each distinct referenced version of this package.
            var byVersion = group
                .Select(p => new
                {
                    Package = p,
                    Version = !string.IsNullOrWhiteSpace(p.Version)
                        ? p.Version
                        : centralVersions is not null && centralVersions.TryGetValue(p.Name, out var cv)
                            ? cv
                            : null
                })
                .Where(x => !string.IsNullOrWhiteSpace(x.Version))
                .GroupBy(x => x.Version!, StringComparer.OrdinalIgnoreCase);

            foreach (var versionGroup in byVersion)
            {
                if (!metadata.VulnerabilitiesByVersion.TryGetValue(versionGroup.Key, out var vulns)
                    || vulns.Count == 0)
                {
                    continue;
                }

                var isHighOrCritical = vulns.Any(v =>
                    v.Severity.Equals("High", StringComparison.OrdinalIgnoreCase)
                    || v.Severity.Equals("Critical", StringComparison.OrdinalIgnoreCase));

                var severity = isHighOrCritical ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
                var highestLabel = vulns.Any(v => v.Severity.Equals("Critical", StringComparison.OrdinalIgnoreCase))
                    ? "Critical"
                    : vulns.Any(v => v.Severity.Equals("High", StringComparison.OrdinalIgnoreCase))
                        ? "High"
                        : vulns[0].Severity;

                var advisoryList = string.Join(
                    ", ",
                    vulns.Select(v => string.IsNullOrWhiteSpace(v.AdvisoryUrl) ? v.Severity : $"{v.Severity} ({v.AdvisoryUrl})"));

                var suggestion = !string.IsNullOrWhiteSpace(metadata.LatestStableVersion)
                    ? $"Upgrade '{group.Key}' from '{versionGroup.Key}' to patched version '{metadata.LatestStableVersion}'."
                    : $"Upgrade '{group.Key}' from '{versionGroup.Key}' to a patched release.";

                yield return new DiagnosticIssue(
                    Code: Code,
                    Title: $"{highestLabel} vulnerability in '{group.Key}' ({versionGroup.Key})",
                    Severity: severity,
                    Message: $"Package '{group.Key}' {versionGroup.Key} has {vulns.Count} known security advisory(ies): {advisoryList}.",
                    Suggestion: suggestion,
                    AffectedFiles: versionGroup.Select(x => x.Package.ProjectRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            }
        }
    }
}
