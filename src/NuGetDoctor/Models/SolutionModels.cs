namespace NuGetDoctor.Models;

/// <summary>
/// Severity level for a diagnostic issue found in a .NET solution.
/// </summary>
public enum DiagnosticSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2
}

/// <summary>
/// Represents a single &lt;PackageReference&gt; item inside a .csproj file.
/// </summary>
public sealed record PackageRef(
    string Name,
    string? Version,
    string ProjectName,
    string ProjectRelativePath,
    bool HasVersionOverride = false);

/// <summary>
/// Parsed metadata and package references from a single .csproj file.
/// </summary>
public sealed record ProjectInfo(
    string Name,
    string FilePath,
    string RelativePath,
    IReadOnlyList<string> TargetFrameworks,
    bool? NullableEnabled,
    bool? ImplicitUsingsEnabled,
    IReadOnlyList<PackageRef> Packages,
    bool IsTestProject = false);

/// <summary>
/// Optional per-repository configuration loaded from .nugetdoctor.json.
/// </summary>
public sealed record NuGetDoctorConfig(
    IReadOnlyList<string> IgnoreDiagnostics,
    IReadOnlyList<string> IgnorePackages,
    IReadOnlyList<string> IgnorePaths)
{
    public static NuGetDoctorConfig Empty { get; } = new([], [], []);
}

/// <summary>
/// Parsed Central Package Management (Directory.Packages.props) configuration.
/// </summary>
public sealed record CpmInfo(
    string FilePath,
    string RelativePath,
    bool IsEnabled,
    IReadOnlyDictionary<string, string> CentralVersions);

/// <summary>
/// A known security vulnerability advisory reported by NuGet.org for a specific package version.
/// </summary>
public sealed record PackageVulnerability(
    string Severity,
    string AdvisoryUrl);

/// <summary>
/// Live metadata fetched from NuGet.org v3 for a single package (opt-in via --check-updates).
/// </summary>
public sealed record NuGetPackageMetadata(
    string PackageId,
    string? LatestStableVersion,
    bool IsDeprecated,
    string? DeprecationMessage,
    string? AlternatePackageId,
    IReadOnlyDictionary<string, IReadOnlyList<PackageVulnerability>>? VulnerabilitiesByVersion = null);

/// <summary>
/// Complete scanned state of a .NET repository or solution directory.
/// </summary>
public sealed record SolutionSnapshot(
    string RootDirectory,
    IReadOnlyList<ProjectInfo> Projects,
    CpmInfo? CentralPackageManagement,
    IReadOnlyDictionary<string, NuGetPackageMetadata>? NuGetMetadata = null);

/// <summary>
/// A single actionable issue discovered by a diagnostic check.
/// </summary>
public sealed record DiagnosticIssue(
    string Code,
    string Title,
    DiagnosticSeverity Severity,
    string Message,
    string? Suggestion,
    IReadOnlyList<string> AffectedFiles);

/// <summary>
/// Final report produced by the diagnostic engine.
/// </summary>
public sealed record DiagnosticReport(
    string RootDirectory,
    DateTimeOffset TimestampUtc,
    int ProjectCount,
    int TotalPackageReferences,
    int UniquePackageCount,
    bool UsesCentralPackageManagement,
    IReadOnlyList<DiagnosticIssue> Issues)
{
    public int ErrorCount => Issues.Count(i => i.Severity == DiagnosticSeverity.Error);
    public int WarningCount => Issues.Count(i => i.Severity == DiagnosticSeverity.Warning);
    public int InfoCount => Issues.Count(i => i.Severity == DiagnosticSeverity.Info);
}
