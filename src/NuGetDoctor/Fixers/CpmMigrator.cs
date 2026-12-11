using System.Text;
using System.Xml.Linq;
using NuGetDoctor.Models;
using NuGetDoctor.Services;

namespace NuGetDoctor.Fixers;

/// <summary>
/// Summary of a Central Package Management (Directory.Packages.props) migration.
/// </summary>
public sealed record CpmMigrationResult(
    string CpmFilePath,
    IReadOnlyDictionary<string, string> CentralizedPackages,
    IReadOnlyList<string> UpdatedProjectFiles,
    IReadOnlyList<string> ResolvedConflicts,
    bool WasDryRun);

/// <summary>
/// Migrates a .NET solution to Central Package Management (Directory.Packages.props),
/// resolving version conflicts to the highest SemVer and stripping inline Version attributes
/// from .csproj files while preserving XML formatting.
/// </summary>
public sealed class CpmMigrator
{
    public CpmMigrationResult Migrate(SolutionSnapshot snapshot, bool dryRun = false)
    {
        var cpmPath = Path.Combine(snapshot.RootDirectory, "Directory.Packages.props");
        var packageVersions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        // Seed with any existing central versions first.
        if (snapshot.CentralPackageManagement is not null)
        {
            foreach (var (name, version) in snapshot.CentralPackageManagement.CentralVersions)
            {
                AddVersion(packageVersions, name, version);
            }
        }

        // Collect all inline package versions across every .csproj.
        foreach (var pkg in snapshot.Projects.SelectMany(p => p.Packages))
        {
            if (!string.IsNullOrWhiteSpace(pkg.Version) && !pkg.HasVersionOverride)
            {
                AddVersion(packageVersions, pkg.Name, pkg.Version);
            }
        }

        var resolvedVersions = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var resolvedConflicts = new List<string>();

        foreach (var (name, versions) in packageVersions)
        {
            var distinct = versions.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var highest = SemVerComparer.PickHighest(distinct);
            resolvedVersions[name] = highest;

            if (distinct.Count > 1)
            {
                resolvedConflicts.Add($"{name}: [{string.Join(", ", distinct)}] -> {highest}");
            }
        }

        var updatedProjects = new List<string>();

        foreach (var project in snapshot.Projects)
        {
            var doc = XDocument.Load(project.FilePath, LoadOptions.PreserveWhitespace);
            var modified = false;

            foreach (var pkgElement in doc.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
            {
                var hasOverride = pkgElement.Attribute("VersionOverride") is not null
                                  || pkgElement.Elements().Any(e => e.Name.LocalName == "VersionOverride");

                if (hasOverride)
                {
                    continue;
                }

                var versionAttr = pkgElement.Attribute("Version");
                if (versionAttr is not null)
                {
                    versionAttr.Remove();
                    modified = true;
                }

                var versionElem = pkgElement.Elements().FirstOrDefault(e => e.Name.LocalName == "Version");
                if (versionElem is not null)
                {
                    versionElem.Remove();
                    modified = true;
                }
            }

            if (modified)
            {
                updatedProjects.Add(project.RelativePath);
                if (!dryRun)
                {
                    doc.Save(project.FilePath, SaveOptions.DisableFormatting);
                }
            }
        }

        if (!dryRun && resolvedVersions.Count > 0)
        {
            var xmlContent = BuildDirectoryPackagesProps(resolvedVersions);
            File.WriteAllText(cpmPath, xmlContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return new CpmMigrationResult(
            CpmFilePath: Path.GetRelativePath(snapshot.RootDirectory, cpmPath).Replace('\\', '/'),
            CentralizedPackages: resolvedVersions,
            UpdatedProjectFiles: updatedProjects,
            ResolvedConflicts: resolvedConflicts,
            WasDryRun: dryRun);
    }

    private static void AddVersion(Dictionary<string, List<string>> map, string name, string version)
    {
        if (!map.TryGetValue(name, out var list))
        {
            list = [];
            map[name] = list;
        }

        list.Add(version);
    }

    private static string BuildDirectoryPackagesProps(SortedDictionary<string, string> packages)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<Project>");
        sb.AppendLine("  <PropertyGroup>");
        sb.AppendLine("    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>");
        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine("  <ItemGroup>");

        foreach (var (name, version) in packages)
        {
            sb.AppendLine($"    <PackageVersion Include=\"{name}\" Version=\"{version}\" />");
        }

        sb.AppendLine("  </ItemGroup>");
        sb.AppendLine("</Project>");
        return sb.ToString();
    }
}
