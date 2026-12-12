using System.Xml.Linq;
using NuGetDoctor.Models;

namespace NuGetDoctor.Services;

/// <summary>
/// Scans a directory for .csproj files and optional Directory.Packages.props
/// and parses them into a clean <see cref="SolutionSnapshot"/>.
/// </summary>
public sealed class SolutionScanner
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        ".git",
        ".vs",
        "node_modules",
        "TestResults"
    };

    private static readonly HashSet<string> TestPackageIndicators = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.NET.Test.Sdk",
        "xunit",
        "xunit.v3",
        "NUnit",
        "MSTest.TestFramework"
    };

    public SolutionSnapshot Scan(string targetPath, NuGetDoctorConfig? config = null)
    {
        var fullPath = Path.GetFullPath(targetPath);

        // Allow passing a .sln/.slnx/.csproj file directly by resolving its parent directory.
        var rootDir = File.Exists(fullPath)
            ? Path.GetDirectoryName(fullPath) ?? fullPath
            : fullPath;

        if (!Directory.Exists(rootDir))
        {
            throw new DirectoryNotFoundException($"Target directory does not exist: {rootDir}");
        }

        var ignoredDirs = new HashSet<string>(IgnoredDirectories, StringComparer.OrdinalIgnoreCase);
        if (config is not null)
        {
            foreach (var ignoredPath in config.IgnorePaths)
            {
                var trimmed = ignoredPath.Trim().Trim('/', '\\');
                if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    ignoredDirs.Add(trimmed);
                }
            }
        }

        var csprojFiles = DiscoverFiles(rootDir, "*.csproj", ignoredDirs)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var projects = csprojFiles
            .Select(file => ParseProject(rootDir, file))
            .ToList();

        var cpmPath = Path.Combine(rootDir, "Directory.Packages.props");
        var cpmInfo = File.Exists(cpmPath) ? ParseCpm(rootDir, cpmPath) : null;

        return new SolutionSnapshot(rootDir, projects, cpmInfo);
    }

    private static List<string> DiscoverFiles(string rootDir, string searchPattern, HashSet<string> ignoredDirs)
    {
        var results = new List<string>();
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            var current = stack.Pop();

            foreach (var file in Directory.EnumerateFiles(current, searchPattern))
            {
                results.Add(file);
            }

            foreach (var subDir in Directory.EnumerateDirectories(current))
            {
                var dirName = Path.GetFileName(subDir);
                var relPath = Path.GetRelativePath(rootDir, subDir).Replace('\\', '/');
                if (!ignoredDirs.Contains(dirName) && !ignoredDirs.Contains(relPath))
                {
                    stack.Push(subDir);
                }
            }
        }

        return results;
    }

    private static ProjectInfo ParseProject(string rootDir, string csprojPath)
    {
        var doc = XDocument.Load(csprojPath, LoadOptions.PreserveWhitespace);
        var projectName = Path.GetFileNameWithoutExtension(csprojPath);
        var relativePath = Path.GetRelativePath(rootDir, csprojPath).Replace('\\', '/');

        // Look up nearest Directory.Build.props walking from project directory up to rootDir.
        var buildPropsDoc = LoadNearestDirectoryBuildProps(Path.GetDirectoryName(csprojPath) ?? rootDir, rootDir);

        var tfms = new List<string>();
        var singleTfm = GetElementValue(doc, "TargetFramework") ?? GetElementValue(buildPropsDoc, "TargetFramework");
        if (!string.IsNullOrWhiteSpace(singleTfm))
        {
            tfms.Add(singleTfm.Trim());
        }

        var multiTfm = GetElementValue(doc, "TargetFrameworks") ?? GetElementValue(buildPropsDoc, "TargetFrameworks");
        if (!string.IsNullOrWhiteSpace(multiTfm))
        {
            tfms.AddRange(
                multiTfm.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        var nullableValue = GetElementValue(doc, "Nullable") ?? GetElementValue(buildPropsDoc, "Nullable");
        bool? nullableEnabled = nullableValue is null
            ? null
            : nullableValue.Equals("enable", StringComparison.OrdinalIgnoreCase);

        var implicitUsingsValue = GetElementValue(doc, "ImplicitUsings") ?? GetElementValue(buildPropsDoc, "ImplicitUsings");
        bool? implicitUsingsEnabled = implicitUsingsValue is null
            ? null
            : implicitUsingsValue.Equals("enable", StringComparison.OrdinalIgnoreCase)
              || implicitUsingsValue.Equals("true", StringComparison.OrdinalIgnoreCase);

        var packages = new List<PackageRef>();
        foreach (var pkgElement in doc.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
        {
            var include = pkgElement.Attribute("Include")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(include))
            {
                continue;
            }

            var version = pkgElement.Attribute("Version")?.Value?.Trim()
                          ?? pkgElement.Elements()
                              .FirstOrDefault(e => e.Name.LocalName == "Version")?
                              .Value?.Trim();

            var hasOverride = pkgElement.Attribute("VersionOverride") is not null
                              || pkgElement.Elements().Any(e => e.Name.LocalName == "VersionOverride");

            packages.Add(new PackageRef(
                Name: include,
                Version: string.IsNullOrWhiteSpace(version) ? null : version,
                ProjectName: projectName,
                ProjectRelativePath: relativePath,
                HasVersionOverride: hasOverride));
        }

        var isTestProjectProp = GetElementValue(doc, "IsTestProject");
        var isTestProject = (isTestProjectProp is not null && isTestProjectProp.Equals("true", StringComparison.OrdinalIgnoreCase))
                            || packages.Any(p => TestPackageIndicators.Contains(p.Name));

        return new ProjectInfo(
            Name: projectName,
            FilePath: csprojPath,
            RelativePath: relativePath,
            TargetFrameworks: tfms.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            NullableEnabled: nullableEnabled,
            ImplicitUsingsEnabled: implicitUsingsEnabled,
            Packages: packages,
            IsTestProject: isTestProject);
    }

    private static CpmInfo ParseCpm(string rootDir, string cpmPath)
    {
        var doc = XDocument.Load(cpmPath, LoadOptions.PreserveWhitespace);
        var relativePath = Path.GetRelativePath(rootDir, cpmPath).Replace('\\', '/');

        var enabledValue = GetElementValue(doc, "ManagePackageVersionsCentrally");
        var isEnabled = enabledValue is not null
                        && enabledValue.Equals("true", StringComparison.OrdinalIgnoreCase);

        var centralVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pkgVersion in doc.Descendants().Where(e => e.Name.LocalName == "PackageVersion"))
        {
            var include = pkgVersion.Attribute("Include")?.Value?.Trim();
            var version = pkgVersion.Attribute("Version")?.Value?.Trim()
                          ?? pkgVersion.Elements()
                              .FirstOrDefault(e => e.Name.LocalName == "Version")?
                              .Value?.Trim();

            if (!string.IsNullOrWhiteSpace(include) && !string.IsNullOrWhiteSpace(version))
            {
                centralVersions[include] = version;
            }
        }

        return new CpmInfo(cpmPath, relativePath, isEnabled, centralVersions);
    }

    private static XDocument? LoadNearestDirectoryBuildProps(string startDir, string rootDir)
    {
        var normalizedRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var current = Path.GetFullPath(startDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        while (!string.IsNullOrEmpty(current))
        {
            var candidate = Path.Combine(current, "Directory.Build.props");
            if (File.Exists(candidate))
            {
                return XDocument.Load(candidate, LoadOptions.PreserveWhitespace);
            }

            if (current.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || parent.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        return null;
    }

    private static string? GetElementValue(XDocument? doc, string localName)
    {
        if (doc is null)
        {
            return null;
        }

        return doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))?
            .Value?.Trim();
    }
}
