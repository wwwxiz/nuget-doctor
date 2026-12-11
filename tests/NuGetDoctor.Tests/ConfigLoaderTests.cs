using NuGetDoctor.Services;
using Xunit;

namespace NuGetDoctor.Tests;

public sealed class ConfigLoaderTests : IDisposable
{
    private readonly string _tempRoot;

    public ConfigLoaderTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"nuget-doctor-config-{Guid.NewGuid():N}");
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
    public void WriteStarterConfig_CreatesFileOnce_AndLoadsCorrectly()
    {
        var createdFirst = ConfigLoader.WriteStarterConfig(_tempRoot, out var filePath);
        var createdSecond = ConfigLoader.WriteStarterConfig(_tempRoot, out _);

        Assert.True(createdFirst);
        Assert.False(createdSecond);
        Assert.True(File.Exists(filePath));

        var loaded = ConfigLoader.Load(_tempRoot);
        Assert.Contains("samples", loaded.IgnorePaths);
    }

    [Fact]
    public void SolutionScanner_SkipsIgnoredPathsFromConfig()
    {
        var realProj = Path.Combine(_tempRoot, "src", "RealApp", "RealApp.csproj");
        var sampleProj = Path.Combine(_tempRoot, "samples", "Demo", "Demo.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(realProj)!);
        Directory.CreateDirectory(Path.GetDirectoryName(sampleProj)!);

        const string csproj = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """;

        File.WriteAllText(realProj, csproj);
        File.WriteAllText(sampleProj, csproj);

        ConfigLoader.WriteStarterConfig(_tempRoot, out _);
        var config = ConfigLoader.Load(_tempRoot);
        var snapshot = new SolutionScanner().Scan(_tempRoot, config);

        var project = Assert.Single(snapshot.Projects);
        Assert.Equal("RealApp", project.Name);
    }
}
