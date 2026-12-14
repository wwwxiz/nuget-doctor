using NuGetDoctor.Diagnostics;
using NuGetDoctor.Fixers;
using NuGetDoctor.Services;
using Xunit;

namespace NuGetDoctor.Tests;

public sealed class FixersTests : IDisposable
{
    private readonly string _tempRoot;

    public FixersTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"nuget-doctor-fixers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void VersionAligner_DryRunDoesNotModifyFiles_ApplyFixesDrift()
    {
        WriteFile("src/A/A.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" Version="3.1.1" />
              </ItemGroup>
            </Project>
            """);

        WriteFile("src/B/B.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" Version="4.2.0" />
              </ItemGroup>
            </Project>
            """);

        var scanner = new SolutionScanner();
        var aligner = new VersionAligner();

        // Dry run previews change without editing disk.
        var dryChanges = aligner.Align(scanner.Scan(_tempRoot), dryRun: true);
        Assert.Single(dryChanges);
        Assert.Equal("3.1.1", dryChanges[0].OldVersion);
        Assert.Equal("4.2.0", dryChanges[0].NewVersion);
        Assert.Contains("3.1.1", File.ReadAllText(Path.Combine(_tempRoot, "src/A/A.csproj")));

        // Real run updates A.csproj and resolves ND001.
        var applied = aligner.Align(scanner.Scan(_tempRoot), dryRun: false);
        Assert.Single(applied);
        Assert.Contains("4.2.0", File.ReadAllText(Path.Combine(_tempRoot, "src/A/A.csproj")));

        var report = new DiagnosticEngine().Analyze(scanner.Scan(_tempRoot));
        Assert.DoesNotContain(report.Issues, i => i.Code == "ND001");
    }

    [Fact]
    public void CpmMigrator_CreatesDirectoryPackagesProps_AndLeavesZeroIssues()
    {
        WriteFile("src/A/A.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" Version="3.1.1" />
                <PackageReference Include="xunit" Version="2.9.3" />
              </ItemGroup>
            </Project>
            """);

        WriteFile("src/B/B.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" Version="4.2.0" />
              </ItemGroup>
            </Project>
            """);

        var scanner = new SolutionScanner();
        var migrator = new CpmMigrator();

        // Dry run does not write Directory.Packages.props
        var dryResult = migrator.Migrate(scanner.Scan(_tempRoot), dryRun: true);
        Assert.True(dryResult.WasDryRun);
        Assert.Single(dryResult.ResolvedConflicts);
        Assert.False(File.Exists(Path.Combine(_tempRoot, "Directory.Packages.props")));

        // Real migration writes Directory.Packages.props and strips Version attributes
        var result = migrator.Migrate(scanner.Scan(_tempRoot), dryRun: false);
        Assert.False(result.WasDryRun);
        Assert.Equal("4.2.0", result.CentralizedPackages["Serilog"]);
        Assert.Equal("2.9.3", result.CentralizedPackages["xunit"]);
        Assert.Equal(2, result.UpdatedProjectFiles.Count);
        Assert.True(File.Exists(Path.Combine(_tempRoot, "Directory.Packages.props")));

        // Re-running diagnostics on the migrated solution should report 0 issues!
        var report = new DiagnosticEngine().Analyze(scanner.Scan(_tempRoot));
        Assert.True(report.UsesCentralPackageManagement);
        Assert.Empty(report.Issues);
    }

    [Fact]
    public void PackagePruner_RemovesUnusedCpmAndDuplicateReferences()
    {
        WriteFile("Directory.Packages.props", """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Serilog" Version="4.2.0" />
                <PackageVersion Include="Unused.Pkg" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """);

        WriteFile("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" />
                <PackageReference Include="Serilog" />
              </ItemGroup>
            </Project>
            """);

        var scanner = new SolutionScanner();
        var pruner = new PackagePruner();

        // Dry run reports both removals without touching files.
        var dryResult = pruner.Prune(scanner.Scan(_tempRoot), dryRun: true);
        Assert.Single(dryResult.RemovedCentralPackages);
        Assert.Single(dryResult.RemovedDuplicateReferences);
        Assert.Contains("Unused.Pkg", File.ReadAllText(Path.Combine(_tempRoot, "Directory.Packages.props")));

        // Real run cleans both files and leaves 0 ND002/ND006 issues.
        var applied = pruner.Prune(scanner.Scan(_tempRoot), dryRun: false);
        Assert.Equal(2, applied.TotalRemoved);
        Assert.DoesNotContain("Unused.Pkg", File.ReadAllText(Path.Combine(_tempRoot, "Directory.Packages.props")));

        var report = new DiagnosticEngine().Analyze(scanner.Scan(_tempRoot));
        Assert.Empty(report.Issues);
    }

    [Fact]
    public void TargetFrameworkAligner_DryRunThenApply_MovesOutlierToMajority()
    {
        WriteFile("src/A/A.csproj", Tfm("net10.0"));
        WriteFile("src/B/B.csproj", Tfm("net10.0"));
        WriteFile("practice/C/C.csproj", Tfm("net11.0"));
        var original = File.ReadAllText(Path.Combine(_tempRoot, "practice/C/C.csproj"));

        var scanner = new SolutionScanner();
        var aligner = new TargetFrameworkAligner();

        var dry = aligner.Align(scanner.Scan(_tempRoot), dryRun: true);
        Assert.Equal("net10.0", dry.Target);
        Assert.True(dry.TargetWasChosenAutomatically);
        var change = Assert.Single(dry.Changes);
        Assert.EndsWith("C.csproj", change.ProjectRelativePath);
        Assert.Equal("net11.0", change.OldFramework);
        Assert.Empty(dry.Skipped);
        Assert.Equal(original, File.ReadAllText(Path.Combine(_tempRoot, "practice/C/C.csproj")));

        aligner.Align(scanner.Scan(_tempRoot));

        // Only the framework value changes; everything else is byte-for-byte the same.
        Assert.Equal(
            original.Replace("net11.0", "net10.0"),
            File.ReadAllText(Path.Combine(_tempRoot, "practice/C/C.csproj")));

        var report = new DiagnosticEngine().Analyze(scanner.Scan(_tempRoot));
        Assert.DoesNotContain(report.Issues, i => i.Code == "ND004");

        var again = aligner.Align(scanner.Scan(_tempRoot));
        Assert.Null(again.Target);
    }

    [Fact]
    public void TargetFrameworkAligner_ExplicitTarget_MovesEveryOtherProject()
    {
        WriteFile("src/A/A.csproj", Tfm("net10.0"));
        WriteFile("src/B/B.csproj", Tfm("net10.0"));
        WriteFile("src/C/C.csproj", Tfm("net11.0"));
        WriteFile("src/Lib/Lib.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """);

        var result = new TargetFrameworkAligner().Align(new SolutionScanner().Scan(_tempRoot), "net11.0");

        Assert.Equal("net11.0", result.Target);
        Assert.False(result.TargetWasChosenAutomatically);
        Assert.Equal(2, result.Changes.Count);
        Assert.All(result.Changes, c => Assert.Equal("net10.0", c.OldFramework));
        var skip = Assert.Single(result.Skipped);
        Assert.EndsWith("Lib.csproj", skip.ProjectRelativePath);
        Assert.Contains("Multi-targets", skip.Reason);
        Assert.Contains("<TargetFramework>net11.0</TargetFramework>", File.ReadAllText(Path.Combine(_tempRoot, "src/A/A.csproj")));
    }

    [Fact]
    public void TargetFrameworkAligner_SkipsInheritedAndPropertyBasedFrameworks()
    {
        WriteFile("src/A/A.csproj", Tfm("net10.0"));
        WriteFile("src/B/B.csproj", Tfm("net10.0"));
        WriteFile("src/C/C.csproj", Tfm("net10.0"));

        // Inherits net8.0 from its own Directory.Build.props.
        WriteFile("legacy/Directory.Build.props", """
            <Project>
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        WriteFile("legacy/Old/Old.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
            </Project>
            """);

        // Framework computed from an MSBuild property.
        WriteFile("tools/Gen/Gen.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <ToolTfm>net9.0</ToolTfm>
                <TargetFramework>$(ToolTfm)</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        var oldBefore = File.ReadAllText(Path.Combine(_tempRoot, "legacy/Old/Old.csproj"));
        var genBefore = File.ReadAllText(Path.Combine(_tempRoot, "tools/Gen/Gen.csproj"));

        var result = new TargetFrameworkAligner().Align(new SolutionScanner().Scan(_tempRoot));

        Assert.Equal("net10.0", result.Target);
        Assert.Empty(result.Changes);
        Assert.Contains(result.Skipped, s => s.ProjectRelativePath.EndsWith("Old.csproj") && s.Reason.Contains("inherited"));
        Assert.Contains(result.Skipped, s => s.ProjectRelativePath.EndsWith("Gen.csproj") && s.Reason.Contains("MSBuild property"));
        Assert.Equal(oldBefore, File.ReadAllText(Path.Combine(_tempRoot, "legacy/Old/Old.csproj")));
        Assert.Equal(genBefore, File.ReadAllText(Path.Combine(_tempRoot, "tools/Gen/Gen.csproj")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TargetFrameworkAligner_PreservesBomAndLineEndings(bool withBom)
    {
        WriteFile("src/A/A.csproj", Tfm("net10.0"));
        WriteFile("src/B/B.csproj", Tfm("net10.0"));

        var path = Path.Combine(_tempRoot, "src/C/C.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var content = Tfm("net8.0").ReplaceLineEndings("\r\n");
        File.WriteAllText(path, content, new System.Text.UTF8Encoding(withBom));

        new TargetFrameworkAligner().Align(new SolutionScanner().Scan(_tempRoot));

        var bytes = File.ReadAllBytes(path);
        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        Assert.Equal(withBom, hasBom);
        Assert.Equal(content.Replace("net8.0", "net10.0"), File.ReadAllText(path));
    }

    private static string Tfm(string tfm) => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>{tfm}</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
          </PropertyGroup>
        </Project>
        """;

    private void WriteFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(_tempRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
