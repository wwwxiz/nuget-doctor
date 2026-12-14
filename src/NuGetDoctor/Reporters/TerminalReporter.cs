using NuGetDoctor.Models;
using Spectre.Console;

namespace NuGetDoctor.Reporters;

/// <summary>
/// Renders a colorized, human-friendly terminal report using Spectre.Console.
/// </summary>
public static class TerminalReporter
{
    /// <summary>Shown instead of a "healthy" verdict when the scan found nothing to check.</summary>
    public const string NoProjectsMessage =
        "No .NET projects (.csproj) were found under this path, so nothing was checked. "
        + "Check the path, or the ignorePaths in .nugetdoctor.json.";

    public static void Render(DiagnosticReport report, IAnsiConsole? console = null)
    {
        var output = console ?? AnsiConsole.Console;

        var noProjects = report.ProjectCount == 0;

        var statusBadge = noProjects
            ? "[bold yellow]NO .NET PROJECTS FOUND[/]"
            : report.ErrorCount > 0
            ? "[bold red]UNHEALTHY[/]"
            : report.WarningCount > 0
                ? "[bold yellow]NEEDS ATTENTION[/]"
                : "[bold green]HEALTHY[/]";

        var cpmBadge = report.UsesCentralPackageManagement
            ? "[green]Enabled[/]"
            : "[grey]Not Enabled[/]";

        var summaryGrid = new Grid();
        summaryGrid.AddColumn();
        summaryGrid.AddColumn();
        summaryGrid.AddRow("[bold]Target:[/]", Markup.Escape(report.RootDirectory));
        summaryGrid.AddRow("[bold]Status:[/]", statusBadge);
        summaryGrid.AddRow("[bold]Projects:[/]", report.ProjectCount.ToString());
        summaryGrid.AddRow("[bold]Packages:[/]", $"{report.UniquePackageCount} unique ({report.TotalPackageReferences} total references)");
        summaryGrid.AddRow("[bold]Central Package Management:[/]", cpmBadge);
        summaryGrid.AddRow(
            "[bold]Diagnostics:[/]",
            $"[red]{report.ErrorCount} error(s)[/], [yellow]{report.WarningCount} warning(s)[/], [blue]{report.InfoCount} info[/]");

        var panel = new Panel(summaryGrid)
            .Header("[bold cyan] NuGetDoctor Report [/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(report.ErrorCount > 0 ? Color.Red : report.WarningCount > 0 || noProjects ? Color.Yellow : Color.Green);

        output.Write(panel);
        output.WriteLine();

        if (noProjects && report.Issues.Count == 0)
        {
            output.MarkupLine($"[yellow]{Markup.Escape(NoProjectsMessage)}[/]");
            return;
        }

        if (report.Issues.Count == 0)
        {
            output.MarkupLine("[bold green]No issues found. Your .NET solution looks great![/]");
            return;
        }

        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn("[bold]Code[/]")
            .AddColumn("[bold]Severity[/]")
            .AddColumn("[bold]Issue & Details[/]");

        foreach (var issue in report.Issues)
        {
            var severityText = issue.Severity switch
            {
                DiagnosticSeverity.Error => "[bold red]ERROR[/]",
                DiagnosticSeverity.Warning => "[bold yellow]WARN[/]",
                _ => "[bold blue]INFO[/]"
            };

            var details = $"[bold]{Markup.Escape(issue.Title)}[/]\n{Markup.Escape(issue.Message)}";
            if (issue.AffectedFiles.Count > 0)
            {
                details += $"\n[grey]Files: {Markup.Escape(FormatFileList(issue.AffectedFiles))}[/]";
            }

            if (!string.IsNullOrWhiteSpace(issue.Suggestion))
            {
                details += $"\n[grey]Fix: {Markup.Escape(issue.Suggestion)}[/]";
            }

            table.AddRow(
                $"[bold]{Markup.Escape(issue.Code)}[/]",
                severityText,
                details);
        }

        output.Write(table);
    }

    /// <summary>
    /// Joins file paths for display, capping the list so a solution-wide issue stays readable.
    /// </summary>
    internal static string FormatFileList(IReadOnlyList<string> files, int max = 5)
    {
        var shown = string.Join(", ", files.Take(max));
        return files.Count > max ? $"{shown}, and {files.Count - max} more" : shown;
    }
}
