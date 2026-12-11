using System.Text;
using NuGetDoctor.Models;

namespace NuGetDoctor.Reporters;

/// <summary>
/// Formats a <see cref="DiagnosticReport"/> as GitHub-flavored Markdown
/// suitable for $GITHUB_STEP_SUMMARY or PR comments.
/// </summary>
public static class MarkdownReporter
{
    public static string Format(DiagnosticReport report)
    {
        var sb = new StringBuilder();

        var statusEmoji = report.ErrorCount > 0
            ? "❌ Unhealthy"
            : report.WarningCount > 0
                ? "⚠️ Needs Attention"
                : "✅ Healthy";

        sb.AppendLine("# 🩺 NuGetDoctor Report");
        sb.AppendLine();
        sb.AppendLine($"**Status:** {statusEmoji}");
        sb.AppendLine();
        sb.AppendLine("| Metric | Value |");
        sb.AppendLine("| --- | --- |");
        sb.AppendLine($"| Projects Scanned | `{report.ProjectCount}` |");
        sb.AppendLine($"| Unique Packages | `{report.UniquePackageCount}` (`{report.TotalPackageReferences}` references) |");
        sb.AppendLine($"| Central Package Management | {(report.UsesCentralPackageManagement ? "✅ Enabled" : "➖ Not Enabled")} |");
        sb.AppendLine($"| Diagnostics | ❌ {report.ErrorCount} error(s) · ⚠️ {report.WarningCount} warning(s) · ℹ️ {report.InfoCount} info |");
        sb.AppendLine();

        if (report.Issues.Count == 0)
        {
            sb.AppendLine("> ✅ No issues found. Your `.NET` solution looks healthy!");
            return sb.ToString();
        }

        sb.AppendLine("## Diagnostics");
        sb.AppendLine();
        sb.AppendLine("| Code | Severity | Issue | Recommendation |");
        sb.AppendLine("| --- | --- | --- | --- |");

        foreach (var issue in report.Issues)
        {
            var sev = issue.Severity switch
            {
                DiagnosticSeverity.Error => "❌ Error",
                DiagnosticSeverity.Warning => "⚠️ Warning",
                _ => "ℹ️ Info"
            };

            var message = EscapeTableCell($"**{issue.Title}** — {issue.Message}");
            var suggestion = EscapeTableCell(issue.Suggestion ?? "—");
            sb.AppendLine($"| `{issue.Code}` | {sev} | {message} | {suggestion} |");
        }

        return sb.ToString();
    }

    private static string EscapeTableCell(string text)
        => text.Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");
}
