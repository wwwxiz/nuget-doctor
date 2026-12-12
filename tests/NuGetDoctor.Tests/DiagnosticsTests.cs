using NuGetDoctor.Diagnostics;
using NuGetDoctor.Models;
using NuGetDoctor.Services;
using Xunit;

namespace NuGetDoctor.Tests;

public sealed class DiagnosticsTests : IDisposable
{
    private readonly string _tempRoot;

    public DiagnosticsTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"nuget-doctor-tests-{Guid.NewGuid():N}");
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
    public void Analyze_DetectsVersionDrift_ND001()
    {
        WriteProject("src/AppA/AppA.csproj", """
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

        WriteProject("src/AppB/AppB.csproj", """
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

        var report = ScanAndAnalyze();

        var drift = Assert.Single(report.Issues, i => i.Code == "ND001");
        Assert.Equal(DiagnosticSeverity.Error, drift.Severity);
        Assert.Contains("Serilog", drift.Message);
        Assert.Contains("4.2.0", drift.Suggestion);
    }

    [Fact]
    public void Analyze_DetectsDuplicatePackageReference_ND002()
    {
        WriteProject("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
              </ItemGroup>
            </Project>
            """);

        var report = ScanAndAnalyze();

        var dup = Assert.Single(report.Issues, i => i.Code == "ND002");
        Assert.Equal(DiagnosticSeverity.Warning, dup.Severity);
        Assert.Contains("Newtonsoft.Json", dup.Message);
    }

    [Fact]
    public void Analyze_DetectsCpmInlineVersionConflict_ND003()
    {
        WriteFile("Directory.Packages.props", """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Serilog" Version="4.2.0" />
              </ItemGroup>
            </Project>
            """);

        WriteProject("src/App/App.csproj", """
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

        var report = ScanAndAnalyze();

        var cpmIssue = Assert.Single(report.Issues, i => i.Code == "ND003");
        Assert.Equal(DiagnosticSeverity.Error, cpmIssue.Severity);
        Assert.Contains("NU1008", cpmIssue.Message);
    }

    [Fact]
    public void Analyze_DetectsMixedAndEolTargetFrameworks_ND004()
    {
        WriteProject("src/OldApp/OldApp.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net6.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);

        WriteProject("src/NewApp/NewApp.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);

        var report = ScanAndAnalyze();

        var tfmIssues = report.Issues.Where(i => i.Code == "ND004").ToList();
        Assert.Equal(2, tfmIssues.Count);
        Assert.Contains(tfmIssues, i => i.Message.Contains("net6.0"));
        Assert.Contains(tfmIssues, i => i.Title.Contains("Inconsistent"));
    }

    [Fact]
    public void Analyze_CleanCpmSolution_HasZeroIssues()
    {
        WriteFile("Directory.Packages.props", """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Serilog" Version="4.2.0" />
              </ItemGroup>
            </Project>
            """);

        WriteProject("src/AppA/AppA.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" />
              </ItemGroup>
            </Project>
            """);

        WriteProject("src/AppB/AppB.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" />
              </ItemGroup>
            </Project>
            """);

        var report = ScanAndAnalyze();

        Assert.Empty(report.Issues);
        Assert.True(report.UsesCentralPackageManagement);
    }

    [Fact]
    public void Analyze_DetectsUnusedCentralPackage_ND006()
    {
        WriteFile("Directory.Packages.props", """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Serilog" Version="4.2.0" />
                <PackageVersion Include="Unused.Library" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """);

        WriteProject("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" />
              </ItemGroup>
            </Project>
            """);

        var report = ScanAndAnalyze();

        var unused = Assert.Single(report.Issues, i => i.Code == "ND006");
        Assert.Equal(DiagnosticSeverity.Warning, unused.Severity);
        Assert.Contains("Unused.Library", unused.Message);
    }

    [Fact]
    public void Analyze_DetectsPrereleaseInProduction_AllowsInTestProject_ND007()
    {
        WriteProject("src/ProdApp/ProdApp.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="SomeLib" Version="2.0.0-beta.1" />
              </ItemGroup>
            </Project>
            """);

        WriteProject("tests/ProdApp.Tests/ProdApp.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
                <IsTestProject>true</IsTestProject>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="TestHelper" Version="1.0.0-rc.2" />
              </ItemGroup>
            </Project>
            """);

        var report = ScanAndAnalyze();

        var prerelease = Assert.Single(report.Issues, i => i.Code == "ND007");
        Assert.Equal(DiagnosticSeverity.Warning, prerelease.Severity);
        Assert.Contains("SomeLib", prerelease.Message);
        Assert.DoesNotContain("TestHelper", prerelease.Message);
    }

    [Fact]
    public void Analyze_DetectsFloatingWildcardVersion_ND008()
    {
        WriteProject("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" Version="4.*" />
              </ItemGroup>
            </Project>
            """);

        var report = ScanAndAnalyze();

        var floating = Assert.Single(report.Issues, i => i.Code == "ND008");
        Assert.Equal(DiagnosticSeverity.Warning, floating.Severity);
        Assert.Contains("4.*", floating.Message);
    }

    [Fact]
    public void Analyze_RespectsConfigIgnoreDiagnosticsAndIgnorePackages()
    {
        WriteProject("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="MyCompany.Beta" Version="1.0.0-beta.1" />
              </ItemGroup>
            </Project>
            """);

        var config = new NuGetDoctorConfig(
            IgnoreDiagnostics: ["ND005"],
            IgnorePackages: ["MyCompany.*"],
            IgnorePaths: []);

        var scanner = new SolutionScanner();
        var engine = new DiagnosticEngine();
        var report = engine.Analyze(scanner.Scan(_tempRoot, config), config);

        Assert.Empty(report.Issues);
    }

    [Fact]
    public void SolutionScanner_InheritsTargetFrameworkAndNullableFromDirectoryBuildProps()
    {
        WriteFile("Directory.Build.props", """
            <Project>
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        WriteProject("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
            </Project>
            """);

        var report = ScanAndAnalyze();

        Assert.Empty(report.Issues);
    }

    [Fact]
    public void Analyze_DetectsOutdatedAndDeprecatedPackages_ND009_ND010()
    {
        WriteProject("src/App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Serilog" Version="3.1.1" />
                <PackageReference Include="Legacy.Pkg" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """);

        var scanner = new SolutionScanner();
        var baseSnapshot = scanner.Scan(_tempRoot);

        var mockedMetadata = new Dictionary<string, NuGetPackageMetadata>(StringComparer.OrdinalIgnoreCase)
        {
            ["Serilog"] = new NuGetPackageMetadata("Serilog", "4.2.0", false, null, null),
            ["Legacy.Pkg"] = new NuGetPackageMetadata("Legacy.Pkg", "1.0.0", true, "No longer maintained", "Modern.Pkg")
        };

        var enrichedSnapshot = baseSnapshot with { NuGetMetadata = mockedMetadata };
        var report = new DiagnosticEngine().Analyze(enrichedSnapshot);

        var outdated = Assert.Single(report.Issues, i => i.Code == "ND009");
        Assert.Contains("3.1.1", outdated.Message);
        Assert.Contains("4.2.0", outdated.Message);

        var deprecated = Assert.Single(report.Issues, i => i.Code == "ND010");
        Assert.Equal(DiagnosticSeverity.Warning, deprecated.Severity);
        Assert.Contains("Modern.Pkg", deprecated.Suggestion);
    }

    private DiagnosticReport ScanAndAnalyze()
    {
        var scanner = new SolutionScanner();
        var engine = new DiagnosticEngine();
        return engine.Analyze(scanner.Scan(_tempRoot));
    }

    private void WriteProject(string relativePath, string content) => WriteFile(relativePath, content);

    private void WriteFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(_tempRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
