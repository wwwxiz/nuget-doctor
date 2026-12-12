using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using NuGetDoctor.Models;

namespace NuGetDoctor.Reporters;

/// <summary>
/// Serializes a <see cref="DiagnosticReport"/> as OASIS SARIF 2.1.0 JSON
/// for native GitHub Code Scanning (github/codeql-action/upload-sarif).
/// </summary>
public static class SarifReporter
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Format(DiagnosticReport report)
    {
        var toolVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.3.0";

        var rules = report.Issues
            .GroupBy(i => i.Code, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SarifRule(
                Id: g.Key,
                Name: g.Key,
                ShortDescription: new SarifMessage(GetRuleShortDescription(g.Key)),
                HelpUri: "https://github.com/wwwxiz/nuget-doctor#built-in-diagnostics"))
            .ToList();

        var results = report.Issues.Select(issue =>
        {
            var level = issue.Severity switch
            {
                DiagnosticSeverity.Error => "error",
                DiagnosticSeverity.Warning => "warning",
                _ => "note"
            };

            var messageText = string.IsNullOrWhiteSpace(issue.Suggestion)
                ? $"{issue.Title}: {issue.Message}"
                : $"{issue.Title}: {issue.Message} Fix: {issue.Suggestion}";

            var locations = issue.AffectedFiles.Count > 0
                ? issue.AffectedFiles.Select(file => new SarifLocation(
                    new SarifPhysicalLocation(
                        new SarifArtifactLocation(file.Replace('\\', '/'))))).ToList()
                : null;

            return new SarifResult(
                RuleId: issue.Code,
                Level: level,
                Message: new SarifMessage(messageText),
                Locations: locations);
        }).ToList();

        var log = new SarifLog(
            Schema: "https://json.schemastore.org/sarif-2.1.0.json",
            Version: "2.1.0",
            Runs:
            [
                new SarifRun(
                    Tool: new SarifTool(
                        new SarifDriver(
                            Name: "NuGetDoctor",
                            Version: toolVersion,
                            InformationUri: "https://github.com/wwwxiz/nuget-doctor",
                            Rules: rules)),
                    Results: results)
            ]);

        return JsonSerializer.Serialize(log, SerializerOptions);
    }

    private static string GetRuleShortDescription(string code) => code.ToUpperInvariant() switch
    {
        "ND001" => "NuGet package version drift across projects",
        "ND002" => "Duplicate PackageReference inside a .csproj",
        "ND003" => "Central Package Management configuration issue",
        "ND004" => "Target framework inconsistency or end-of-life .NET version",
        "ND005" => "C# Nullable reference types not enabled",
        "ND006" => "Unused PackageVersion in Directory.Packages.props",
        "ND007" => "Prerelease NuGet package in non-test project",
        "ND008" => "Floating wildcard NuGet package version",
        "ND009" => "Outdated NuGet package",
        "ND010" => "Deprecated NuGet package",
        "ND011" => "Known security vulnerability (CVE) in NuGet package",
        _ => "NuGetDoctor diagnostic"
    };

    private sealed record SarifLog(
        [property: JsonPropertyName("$schema")] string Schema,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("runs")] IReadOnlyList<SarifRun> Runs);

    private sealed record SarifRun(
        [property: JsonPropertyName("tool")] SarifTool Tool,
        [property: JsonPropertyName("results")] IReadOnlyList<SarifResult> Results);

    private sealed record SarifTool(
        [property: JsonPropertyName("driver")] SarifDriver Driver);

    private sealed record SarifDriver(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("informationUri")] string InformationUri,
        [property: JsonPropertyName("rules")] IReadOnlyList<SarifRule> Rules);

    private sealed record SarifRule(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("shortDescription")] SarifMessage ShortDescription,
        [property: JsonPropertyName("helpUri")] string HelpUri);

    private sealed record SarifResult(
        [property: JsonPropertyName("ruleId")] string RuleId,
        [property: JsonPropertyName("level")] string Level,
        [property: JsonPropertyName("message")] SarifMessage Message,
        [property: JsonPropertyName("locations")] IReadOnlyList<SarifLocation>? Locations);

    private sealed record SarifMessage(
        [property: JsonPropertyName("text")] string Text);

    private sealed record SarifLocation(
        [property: JsonPropertyName("physicalLocation")] SarifPhysicalLocation PhysicalLocation);

    private sealed record SarifPhysicalLocation(
        [property: JsonPropertyName("artifactLocation")] SarifArtifactLocation ArtifactLocation);

    private sealed record SarifArtifactLocation(
        [property: JsonPropertyName("uri")] string Uri);
}
