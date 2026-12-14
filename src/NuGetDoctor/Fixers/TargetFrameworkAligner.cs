using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuGetDoctor.Models;
using NuGetDoctor.Services;

namespace NuGetDoctor.Fixers;

/// <summary>
/// A <c>&lt;TargetFramework&gt;</c> change planned or applied to a .csproj file.
/// </summary>
public sealed record TfmAlignmentChange(
    string ProjectRelativePath,
    string OldFramework,
    string NewFramework);

/// <summary>
/// A project that is out of line but could not be edited safely, with the reason.
/// </summary>
public sealed record TfmAlignmentSkip(
    string ProjectRelativePath,
    string CurrentFramework,
    string Reason);

/// <summary>
/// Result of an <c>align-tfm</c> run. <see cref="Target"/> is null when the solution is already aligned.
/// </summary>
public sealed record TfmAlignmentResult(
    string? Target,
    bool TargetWasChosenAutomatically,
    IReadOnlyList<TfmAlignmentChange> Changes,
    IReadOnlyList<TfmAlignmentSkip> Skipped);

/// <summary>
/// Aligns single-target projects on one <c>&lt;TargetFramework&gt;</c>: the framework ND004 picks
/// (most common, newest on a tie), or an explicit target passed with <c>--to</c>.
/// Only edits a framework the .csproj declares itself as a literal value; anything inherited,
/// computed from a property, conditional, or multi-targeted is reported as skipped.
/// </summary>
public sealed partial class TargetFrameworkAligner
{
    [GeneratedRegex(@"^net[a-z]*\d+(\.\d+)*(-[a-z0-9.]+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex TfmPattern();

    /// <summary>True when <paramref name="tfm"/> looks like a .NET target framework moniker.</summary>
    public static bool IsValidFramework(string tfm) => TfmPattern().IsMatch(tfm);

    public TfmAlignmentResult Align(SolutionSnapshot snapshot, string? targetOverride = null, bool dryRun = false)
    {
        string target;
        IReadOnlyList<ProjectInfo> candidates;
        var skipped = new List<TfmAlignmentSkip>();

        if (!string.IsNullOrWhiteSpace(targetOverride))
        {
            target = targetOverride.Trim();
            candidates = snapshot.Projects
                .Where(p => p.TargetFrameworks.Count == 1
                    && !p.TargetFrameworks[0].Equals(target, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // With an explicit target the user is asking about every project, so say why
            // multi-targeting ones were left alone.
            skipped.AddRange(snapshot.Projects
                .Where(p => p.TargetFrameworks.Count > 1)
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(p => new TfmAlignmentSkip(
                    p.RelativePath,
                    string.Join(";", p.TargetFrameworks),
                    "Multi-targets with <TargetFrameworks>; edit it by hand.")));
        }
        else
        {
            var plan = TargetFrameworkPlanner.Plan(snapshot.Projects);
            if (plan is null)
            {
                return new TfmAlignmentResult(null, true, [], []);
            }

            target = plan.Target;
            candidates = plan.Outliers;
        }

        var changes = new List<TfmAlignmentChange>();

        foreach (var project in candidates)
        {
            var current = project.TargetFrameworks[0];
            var reason = TryRewrite(project.FilePath, target, dryRun);

            if (reason is null)
            {
                changes.Add(new TfmAlignmentChange(project.RelativePath, current, target));
            }
            else
            {
                skipped.Add(new TfmAlignmentSkip(project.RelativePath, current, reason));
            }
        }

        return new TfmAlignmentResult(target, string.IsNullOrWhiteSpace(targetOverride), changes, skipped);
    }

    /// <summary>
    /// Replaces the project's single literal &lt;TargetFramework&gt; value. Returns null on success,
    /// or the reason the file was left untouched.
    /// </summary>
    private static string? TryRewrite(string projectPath, string target, bool dryRun)
    {
        // Keep a UTF-8 BOM only if the file already had one.
        var bytes = File.ReadAllBytes(projectPath);
        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: hasBom);
        var text = encoding.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));

        XDocument doc;
        try
        {
            doc = XDocument.Parse(text);
        }
        catch (System.Xml.XmlException)
        {
            return "Project file is not valid XML.";
        }

        var elements = doc.Descendants().Where(e => e.Name.LocalName == "TargetFramework").ToList();
        if (elements.Count == 0)
        {
            return "Framework is inherited (e.g. from Directory.Build.props); change it there.";
        }

        if (elements.Count > 1 || elements[0].Attribute("Condition") is not null
            || elements[0].Parent?.Attribute("Condition") is not null)
        {
            return "<TargetFramework> is set conditionally or more than once; edit it by hand.";
        }

        var value = elements[0].Value.Trim();
        if (value.Contains("$(", StringComparison.Ordinal))
        {
            return $"<TargetFramework> comes from an MSBuild property ({value}); change the property instead.";
        }

        // Edit the text in place so formatting, comments, BOM and line endings are preserved.
        // The match count must be exactly 1: a second hit (e.g. inside an XML comment) is ambiguous.
        var pattern = new Regex(
            @"(<TargetFramework\s*>)\s*" + Regex.Escape(value) + @"\s*(</TargetFramework\s*>)",
            RegexOptions.IgnoreCase);

        if (pattern.Matches(text).Count != 1)
        {
            return "Could not locate a single <TargetFramework> element to edit safely; edit it by hand.";
        }

        if (!dryRun)
        {
            var updated = pattern.Replace(text, m => m.Groups[1].Value + target + m.Groups[2].Value, 1);
            File.WriteAllText(projectPath, updated, encoding);
        }

        return null;
    }
}
