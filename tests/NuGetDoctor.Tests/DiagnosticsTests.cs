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
