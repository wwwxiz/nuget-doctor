using System.Text;
using System.Text.Json;
using NuGetDoctor.Models;

namespace NuGetDoctor.Services;

/// <summary>
/// Loads and creates optional .nugetdoctor.json configuration files.
/// </summary>
public static class ConfigLoader
{
    public const string DefaultFileName = ".nugetdoctor.json";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static NuGetDoctorConfig Load(string targetPath, string? explicitConfigPath = null)
    {
        var fullTarget = Path.GetFullPath(targetPath);
        var rootDir = File.Exists(fullTarget)
            ? Path.GetDirectoryName(fullTarget) ?? fullTarget
            : fullTarget;

        string? configPath;
        if (!string.IsNullOrWhiteSpace(explicitConfigPath))
        {
            configPath = Path.GetFullPath(explicitConfigPath);
            if (!File.Exists(configPath))
            {
                throw new FileNotFoundException($"Configuration file not found: {configPath}", configPath);
            }
        }
        else
        {
            var defaultPath = Path.Combine(rootDir, DefaultFileName);
            configPath = File.Exists(defaultPath) ? defaultPath : null;
        }

        if (configPath is null)
        {
            return NuGetDoctorConfig.Empty;
        }

        var json = File.ReadAllText(configPath);
        var dto = JsonSerializer.Deserialize<ConfigDto>(json, ReadOptions);
        if (dto is null)
        {
            return NuGetDoctorConfig.Empty;
        }

        return new NuGetDoctorConfig(
            IgnoreDiagnostics: dto.IgnoreDiagnostics ?? [],
            IgnorePackages: dto.IgnorePackages ?? [],
            IgnorePaths: dto.IgnorePaths ?? []);
    }

    /// <summary>
    /// Writes a starter .nugetdoctor.json file into the target directory.
    /// Returns false if the file already exists.
    /// </summary>
    public static bool WriteStarterConfig(string directory, out string filePath)
    {
        var fullDir = Path.GetFullPath(directory);
        if (!Directory.Exists(fullDir))
        {
            throw new DirectoryNotFoundException($"Target directory does not exist: {fullDir}");
        }

        filePath = Path.Combine(fullDir, DefaultFileName);
        if (File.Exists(filePath))
        {
            return false;
        }

        const string starterJson = """
            {
              "ignoreDiagnostics": [],
              "ignorePackages": [],
              "ignorePaths": [
                "samples"
              ]
            }
            """;

        File.WriteAllText(filePath, starterJson + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return true;
    }

    private sealed class ConfigDto
    {
        public List<string>? IgnoreDiagnostics { get; set; }
        public List<string>? IgnorePackages { get; set; }
        public List<string>? IgnorePaths { get; set; }
    }
}
