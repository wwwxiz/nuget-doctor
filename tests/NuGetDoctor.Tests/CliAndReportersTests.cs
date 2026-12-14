using System.Text.Json;
using NuGetDoctor.Cli;
using NuGetDoctor.Models;
using NuGetDoctor.Reporters;
using Spectre.Console;
using Xunit;

namespace NuGetDoctor.Tests;

public sealed class CliAndReportersTests
{
    [Fact]
    public void CliParser_ParsesCheckCommandWithFlags()
    {
        var opts = CliParser.Parse(["check", "./my-repo", "--format", "markdown", "--strict"]);

        Assert.Null(opts.ErrorMessage);
        Assert.Equal("check", opts.Command);
        Assert.Equal("./my-repo", opts.TargetPath);
        Assert.Equal(OutputFormat.Markdown, opts.Format);
        Assert.True(opts.Strict);
    }

    [Fact]
    public void CliParser_ParsesMigrateCpmDryRun()
    {
        var opts = CliParser.Parse(["migrate-cpm", ".", "--dry-run"]);

        Assert.Null(opts.ErrorMessage);
        Assert.Equal("migrate-cpm", opts.Command);
        Assert.True(opts.DryRun);
    }

    [Fact]
    public void CliParser_ParsesAlignTfmWithTarget()
    {
        var opts = CliParser.Parse(["align-tfm", ".", "--to", "net11.0", "--dry-run"]);

        Assert.Null(opts.ErrorMessage);
        Assert.Equal("align-tfm", opts.Command);
        Assert.Equal("net11.0", opts.ToFramework);
        Assert.True(opts.DryRun);
    }

    [Theory]
    [InlineData("check", "--to", "net10.0")]
    [InlineData("align-tfm", "--to", "10.0")]
    [InlineData("align-tfm", "--to")]
    public void CliParser_RejectsInvalidToUsage(params string[] args)
    {
        Assert.NotNull(CliParser.Parse(args).ErrorMessage);
    }

    [Fact]
    public void CliParser_RejectsMistypedCommandFollowedByPath()
    {
        var opts = CliParser.Parse(["algin-tfm", ".", "--dry-run"]);

        Assert.NotNull(opts.ErrorMessage);
        Assert.Contains("Unknown command 'algin-tfm'", opts.ErrorMessage);
        Assert.Contains("align-tfm", opts.ErrorMessage);
    }

    [Fact]
    public void CliParser_RejectsLoneUnknownWordThatIsNotAPath()
    {
        var opts = CliParser.Parse(["algin-tfm"]);

        Assert.NotNull(opts.ErrorMessage);
        Assert.Contains("not a command or an existing path", opts.ErrorMessage);
    }

    [Fact]
    public void CliParser_RejectsSecondPath()
    {
        var opts = CliParser.Parse(["check", "./repo", "extra"]);

        Assert.NotNull(opts.ErrorMessage);
        Assert.Contains("Unexpected argument 'extra'", opts.ErrorMessage);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("./some/repo")]
    public void CliParser_PathWithoutCommand_DefaultsToCheck(string path)
    {
        var opts = CliParser.Parse([path]);

        Assert.Null(opts.ErrorMessage);
        Assert.Equal("check", opts.Command);
        Assert.Equal(path, opts.TargetPath);
    }

    [Fact]
    public void CliParser_ExistingDirectoryNamedLikeACommand_IsAcceptedAsPath()
    {
        var name = $"repo-{Guid.NewGuid():N}";
        Directory.CreateDirectory(name);
        try
        {
            var opts = CliParser.Parse([name]);

            Assert.Null(opts.ErrorMessage);
            Assert.Equal("check", opts.Command);
            Assert.Equal(name, opts.TargetPath);
        }
        finally
        {
            Directory.Delete(name);
        }
    }

    [Fact]
    public void TerminalReporter_ZeroProjects_SaysNothingWasChecked()
    {
        var output = RenderTerminal(EmptyReport(projectCount: 0));

        Assert.Contains("NO .NET PROJECTS FOUND", output);
        Assert.Contains("No .NET projects (.csproj) were found", output);
        Assert.DoesNotContain("HEALTHY", output);
        Assert.DoesNotContain("looks great", output);
    }

    [Fact]
    public void TerminalReporter_ProjectsWithoutIssues_IsHealthy()
    {
        var output = RenderTerminal(EmptyReport(projectCount: 2));

        Assert.Contains("HEALTHY", output);
        Assert.Contains("looks great", output);
        Assert.DoesNotContain("NO .NET PROJECTS", output);
    }

    [Fact]
    public void MarkdownReporter_ZeroProjects_SaysNothingWasChecked()
    {
        var markdown = MarkdownReporter.Format(EmptyReport(projectCount: 0));

        Assert.Contains("No .NET Projects Found", markdown);
        Assert.Contains("`.nugetdoctor.json`", markdown);
        Assert.DoesNotContain("Healthy", markdown);
        Assert.DoesNotContain("looks healthy", markdown);
    }

    private static DiagnosticReport EmptyReport(int projectCount) => new(
        RootDirectory: "/repo",
        TimestampUtc: DateTimeOffset.UtcNow,
        ProjectCount: projectCount,
        TotalPackageReferences: 0,
        UniquePackageCount: 0,
        UsesCentralPackageManagement: false,
        Issues: []);

    private static string RenderTerminal(DiagnosticReport report)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 200;

        TerminalReporter.Render(report, console);
        return writer.ToString();
    }

    [Fact]
    public void CliParser_ReturnsErrorOnInvalidFormat()
    {
        var opts = CliParser.Parse(["check", "--format", "xml"]);

        Assert.NotNull(opts.ErrorMessage);
        Assert.Contains("Invalid --format", opts.ErrorMessage);
    }

    [Fact]
    public void CliParser_ParsesInitAndConfigFlag()
    {
        var initOpts = CliParser.Parse(["init", "./repo"]);
        Assert.Null(initOpts.ErrorMessage);
        Assert.Equal("init", initOpts.Command);
        Assert.Equal("./repo", initOpts.TargetPath);

        var checkOpts = CliParser.Parse(["check", ".", "--config", "custom.json"]);
        Assert.Null(checkOpts.ErrorMessage);
        Assert.Equal("custom.json", checkOpts.ConfigPath);
    }

    [Fact]
    public void CliParser_ParsesPruneAndCheckUpdates()
    {
        var pruneOpts = CliParser.Parse(["prune", ".", "--dry-run"]);
        Assert.Null(pruneOpts.ErrorMessage);
        Assert.Equal("prune", pruneOpts.Command);
        Assert.True(pruneOpts.DryRun);

        var updatesOpts = CliParser.Parse(["check", ".", "--check-updates"]);
        Assert.Null(updatesOpts.ErrorMessage);
        Assert.True(updatesOpts.CheckUpdates);

        var sarifOpts = CliParser.Parse(["check", ".", "--format", "sarif"]);
        Assert.Null(sarifOpts.ErrorMessage);
        Assert.Equal(OutputFormat.Sarif, sarifOpts.Format);
    }

    [Fact]
    public void SarifReporter_ProducesValidSarif210Output()
    {
        var report = new DiagnosticReport(
            RootDirectory: "/repo",
            TimestampUtc: DateTimeOffset.UtcNow,
            ProjectCount: 1,
            TotalPackageReferences: 1,
            UniquePackageCount: 1,
            UsesCentralPackageManagement: false,
            Issues:
            [
                new DiagnosticIssue(
                    Code: "ND011",
                    Title: "High vulnerability in 'Newtonsoft.Json' (12.0.1)",
                    Severity: DiagnosticSeverity.Error,
                    Message: "Known CVE advisory.",
                    Suggestion: "Upgrade to 13.0.3.",
                    AffectedFiles: ["src/App/App.csproj"])
            ]);

        var sarif = SarifReporter.Format(report);
        using var doc = JsonDocument.Parse(sarif);

        Assert.Equal("2.1.0", doc.RootElement.GetProperty("version").GetString());
        var run = doc.RootElement.GetProperty("runs")[0];
        Assert.Equal("NuGetDoctor", run.GetProperty("tool").GetProperty("driver").GetProperty("name").GetString());

        var result = run.GetProperty("results")[0];
        Assert.Equal("ND011", result.GetProperty("ruleId").GetString());
        Assert.Equal("error", result.GetProperty("level").GetString());
        var uri = result.GetProperty("locations")[0]
            .GetProperty("physicalLocation")
            .GetProperty("artifactLocation")
            .GetProperty("uri")
            .GetString();
        Assert.Equal("src/App/App.csproj", uri);
    }

    [Fact]
    public void MarkdownAndJsonReporters_ProduceValidOutput()
    {
        var report = new DiagnosticReport(
            RootDirectory: "/repo",
            TimestampUtc: DateTimeOffset.UtcNow,
            ProjectCount: 2,
            TotalPackageReferences: 4,
            UniquePackageCount: 3,
            UsesCentralPackageManagement: true,
            Issues: []);

        var markdown = MarkdownReporter.Format(report);
        Assert.Contains("NuGetDoctor Report", markdown);
        Assert.Contains("Healthy", markdown);

        var json = JsonReporter.Format(report);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetProperty("projectCount").GetInt32());
        Assert.True(doc.RootElement.GetProperty("usesCentralPackageManagement").GetBoolean());
    }

    [Fact]
    public void MarkdownReporter_ListsAffectedFiles_CappedAtFive()
    {
        var files = Enumerable.Range(1, 7).Select(i => $"src/P{i}/P{i}.csproj").ToList();
        var report = new DiagnosticReport(
            RootDirectory: "/repo",
            TimestampUtc: DateTimeOffset.UtcNow,
            ProjectCount: 7,
            TotalPackageReferences: 0,
            UniquePackageCount: 0,
            UsesCentralPackageManagement: false,
            Issues:
            [
                new DiagnosticIssue(
                    Code: "ND004",
                    Title: "Inconsistent target frameworks across solution",
                    Severity: DiagnosticSeverity.Warning,
                    Message: "Mixed frameworks.",
                    Suggestion: "Set <TargetFramework>net10.0</TargetFramework>.",
                    AffectedFiles: files)
            ]);

        var markdown = MarkdownReporter.Format(report);

        Assert.Contains("Files: `src/P1/P1.csproj`", markdown);
        Assert.Contains("`src/P5/P5.csproj`, and 2 more", markdown);
        Assert.DoesNotContain("src/P6/P6.csproj", markdown);
        Assert.Contains("&lt;TargetFramework&gt;net10.0", markdown);
    }
}
