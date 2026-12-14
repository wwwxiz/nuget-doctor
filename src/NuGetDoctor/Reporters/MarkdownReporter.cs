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

        var statusEmoji = report.ProjectCount == 0
            ? "➖ No .NET Projects Found"
            : report.ErrorCount > 0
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

        if (report.ProjectCount == 0 && report.Issues.Count == 0)
        {
            sb.AppendLine($"> ⚠️ {TerminalReporter.NoProjectsMessage.Replace(".nugetdoctor.json", "`.nugetdoctor.json`")}");
            return sb.ToString();
        }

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

            var text = EscapeHtml($"**{issue.Title}** — {issue.Message}");
            if (issue.AffectedFiles.Count > 0)
            {
                text += $"<br>Files: {string.Join(", ", issue.AffectedFiles.Take(5).Select(f => $"`{f}`"))}";
                if (issue.AffectedFiles.Count > 5)
                {
                    text += $", and {issue.AffectedFiles.Count - 5} more";
                }
            }

            var message = EscapeTableCell(text);
            var suggestion = EscapeTableCell(EscapeHtml(issue.Suggestion ?? "—"));
            sb.AppendLine($"| `{issue.Code}` | {sev} | {message} | {suggestion} |");
        }

        return sb.ToString();
    }

    // GitHub renders raw <Tags> in table cells as HTML and hides them, e.g. "<TargetFramework>".
    private static string EscapeHtml(string text)
        => text.Replace("<", "&lt;").Replace(">", "&gt;");

    private static string EscapeTableCell(string text)
        => text.Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");
}
