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

    private void WriteFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(_tempRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
