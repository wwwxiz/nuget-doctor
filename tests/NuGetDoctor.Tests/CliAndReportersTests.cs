using System.Text.Json;
using NuGetDoctor.Cli;
using NuGetDoctor.Models;
using NuGetDoctor.Reporters;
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
}
