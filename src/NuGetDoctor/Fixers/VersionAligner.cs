using System.Xml.Linq;
using NuGetDoctor.Models;
using NuGetDoctor.Services;

namespace NuGetDoctor.Fixers;

/// <summary>
/// Describes a single package version update planned or applied to a .csproj file.
/// </summary>
public sealed record VersionAlignmentChange(
    string ProjectRelativePath,
    string PackageName,
    string OldVersion,
    string NewVersion);

/// <summary>
/// Aligns drifted NuGet package versions across all .csproj files to the highest
/// semantic version referenced in the solution.
/// </summary>
public sealed class VersionAligner
{
    public IReadOnlyList<VersionAlignmentChange> Align(SolutionSnapshot snapshot, bool dryRun = false)
    {
        // Determine the highest version for each package that has drift.
        var targetVersions = snapshot.Projects
            .SelectMany(p => p.Packages)
            .Where(pkg => !string.IsNullOrWhiteSpace(pkg.Version))
            .GroupBy(pkg => pkg.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(r => r.Version!).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .ToDictionary(
                g => g.Key,
                g => SemVerComparer.PickHighest(g.Select(r => r.Version!)),
                StringComparer.OrdinalIgnoreCase);

        if (targetVersions.Count == 0)
        {
            return [];
        }

        var changes = new List<VersionAlignmentChange>();

        foreach (var project in snapshot.Projects)
        {
            var doc = XDocument.Load(project.FilePath, LoadOptions.PreserveWhitespace);
            var modified = false;

            foreach (var pkgElement in doc.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
            {
                var include = pkgElement.Attribute("Include")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(include) || !targetVersions.TryGetValue(include, out var targetVersion))
                {
                    continue;
                }

                var versionAttr = pkgElement.Attribute("Version");
                if (versionAttr is not null && !versionAttr.Value.Trim().Equals(targetVersion, StringComparison.OrdinalIgnoreCase))
                {
                    changes.Add(new VersionAlignmentChange(
                        project.RelativePath,
                        include,
                        versionAttr.Value.Trim(),
                        targetVersion));

                    versionAttr.Value = targetVersion;
                    modified = true;
                    continue;
                }

                var versionElem = pkgElement.Elements().FirstOrDefault(e => e.Name.LocalName == "Version");
                if (versionElem is not null && !versionElem.Value.Trim().Equals(targetVersion, StringComparison.OrdinalIgnoreCase))
                {
                    changes.Add(new VersionAlignmentChange(
                        project.RelativePath,
                        include,
                        versionElem.Value.Trim(),
                        targetVersion));

                    versionElem.Value = targetVersion;
                    modified = true;
                }
            }

            if (modified && !dryRun)
            {
                doc.Save(project.FilePath, SaveOptions.DisableFormatting);
            }
        }

        return changes;
    }
}
