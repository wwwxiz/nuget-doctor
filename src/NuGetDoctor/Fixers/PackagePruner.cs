using System.Xml.Linq;
using NuGetDoctor.Models;
using NuGetDoctor.Services;

namespace NuGetDoctor.Fixers;

/// <summary>
/// Describes a single removed package item from either Directory.Packages.props or a .csproj.
/// </summary>
public sealed record PrunedItem(
    string FilePath,
    string PackageName,
    string Reason);

/// <summary>
/// Summary of a <c>nuget-doctor prune</c> run.
/// </summary>
public sealed record PruneResult(
    IReadOnlyList<PrunedItem> RemovedCentralPackages,
    IReadOnlyList<PrunedItem> RemovedDuplicateReferences,
    IReadOnlyList<string> UpdatedFiles,
    bool WasDryRun)
{
    public int TotalRemoved => RemovedCentralPackages.Count + RemovedDuplicateReferences.Count;
}

/// <summary>
/// Automatically removes unused &lt;PackageVersion&gt; entries from Directory.Packages.props
/// and deduplicates duplicate &lt;PackageReference&gt; entries inside .csproj files.
/// </summary>
public sealed class PackagePruner
{
    public PruneResult Prune(SolutionSnapshot snapshot, bool dryRun = false)
    {
        var removedCentral = new List<PrunedItem>();
        var removedDuplicates = new List<PrunedItem>();
        var updatedFiles = new List<string>();

        // 1. Remove unused <PackageVersion> entries from Directory.Packages.props.
        var cpm = snapshot.CentralPackageManagement;
        if (cpm is not null && cpm.IsEnabled && cpm.CentralVersions.Count > 0)
        {
            var referenced = snapshot.Projects
                .SelectMany(p => p.Packages)
                .Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var doc = XDocument.Load(cpm.FilePath, LoadOptions.PreserveWhitespace);
            var elementsToRemove = doc.Descendants()
                .Where(e => e.Name.LocalName == "PackageVersion")
                .Where(e =>
                {
                    var inc = e.Attribute("Include")?.Value?.Trim();
                    return !string.IsNullOrWhiteSpace(inc) && !referenced.Contains(inc);
                })
                .ToList();

            if (elementsToRemove.Count > 0)
            {
                foreach (var elem in elementsToRemove)
                {
                    var name = elem.Attribute("Include")!.Value.Trim();
                    removedCentral.Add(new PrunedItem(cpm.RelativePath, name, "Unused in Directory.Packages.props"));
                    RemoveElementWithLeadingIndent(elem);
                }

                updatedFiles.Add(cpm.RelativePath);
                if (!dryRun)
                {
                    doc.Save(cpm.FilePath, SaveOptions.DisableFormatting);
                }
            }
        }

        // 2. Deduplicate duplicate <PackageReference> items inside each .csproj.
        foreach (var project in snapshot.Projects)
        {
            var doc = XDocument.Load(project.FilePath, LoadOptions.PreserveWhitespace);
            var pkgElements = doc.Descendants()
                .Where(e => e.Name.LocalName == "PackageReference")
                .Where(e => !string.IsNullOrWhiteSpace(e.Attribute("Include")?.Value))
                .ToList();

            var duplicateGroups = pkgElements
                .GroupBy(e => e.Attribute("Include")!.Value.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .ToList();

            if (duplicateGroups.Count == 0)
            {
                continue;
            }

            foreach (var group in duplicateGroups)
            {
                // Keep the element with the highest SemVer (or the first element if unversioned).
                var ordered = group
                    .OrderByDescending(GetElementVersion, SemVerComparer.Instance)
                    .ToList();

                foreach (var dup in ordered.Skip(1))
                {
                    removedDuplicates.Add(new PrunedItem(
                        project.RelativePath,
                        group.Key,
                        $"Duplicate <PackageReference> in {project.Name}"));

                    RemoveElementWithLeadingIndent(dup);
                }
            }

            updatedFiles.Add(project.RelativePath);
            if (!dryRun)
            {
                doc.Save(project.FilePath, SaveOptions.DisableFormatting);
            }
        }

        return new PruneResult(removedCentral, removedDuplicates, updatedFiles, dryRun);
    }

    private static string? GetElementVersion(XElement pkgElement)
    {
        return pkgElement.Attribute("Version")?.Value?.Trim()
               ?? pkgElement.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value?.Trim();
    }

    private static void RemoveElementWithLeadingIndent(XElement element)
    {
        // Also remove the preceding whitespace/newline text node so no stray blank line is left behind.
        if (element.PreviousNode is XText prevText && string.IsNullOrWhiteSpace(prevText.Value))
        {
            prevText.Remove();
        }

        element.Remove();
    }
}
