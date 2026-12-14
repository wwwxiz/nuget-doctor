using System.Reflection;
using NuGetDoctor.Cli;
using NuGetDoctor.Diagnostics;
using NuGetDoctor.Fixers;
using NuGetDoctor.Reporters;
using NuGetDoctor.Services;
using Spectre.Console;

var options = CliParser.Parse(args);

if (!string.IsNullOrWhiteSpace(options.ErrorMessage))
{
    Console.Error.WriteLine($"Error: {options.ErrorMessage}");
    return 2;
}

if (options.ShowVersion)
{
    var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0";
    Console.WriteLine($"NuGetDoctor v{version}");
    return 0;
}

if (options.ShowHelp)
{
    PrintHelp();
    return 0;
}

try
{
    if (options.Command == "init")
    {
        return RunInit(options.TargetPath);
    }

    var config = ConfigLoader.Load(options.TargetPath, options.ConfigPath);
    var scanner = new SolutionScanner();
    var snapshot = scanner.Scan(options.TargetPath, config);

    // Fixers have nothing to do without projects; say so rather than "already aligned".
    if (snapshot.Projects.Count == 0 && options.Command != "check")
    {
        AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(TerminalReporter.NoProjectsMessage)}[/]");
        return 0;
    }

    return options.Command switch
    {
        "check" => await RunCheckAsync(snapshot, config, options),
        "align" => RunAlign(snapshot, options),
        "align-tfm" => RunAlignTfm(snapshot, options),
        "migrate-cpm" => RunMigrateCpm(snapshot, options),
        "prune" => RunPrune(snapshot, options),
        _ => 2
    };
}
catch (FileNotFoundException ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 2;
}
catch (DirectoryNotFoundException ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Unexpected error: {ex.Message}");
    return 2;
}

static int RunInit(string targetPath)
{
    var created = ConfigLoader.WriteStarterConfig(targetPath, out var filePath);
    if (created)
    {
        AnsiConsole.MarkupLine($"[green]Created starter config:[/] {Markup.Escape(filePath)}");
    }
    else
    {
        AnsiConsole.MarkupLine($"[yellow]Config already exists:[/] {Markup.Escape(filePath)}");
    }

    return 0;
}

static async Task<int> RunCheckAsync(
    NuGetDoctor.Models.SolutionSnapshot snapshot,
    NuGetDoctor.Models.NuGetDoctorConfig config,
    CliOptions options)
{
    if (options.CheckUpdates)
    {
        var packageIds = snapshot.Projects
            .SelectMany(p => p.Packages)
            .Select(p => p.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (packageIds.Count > 0)
        {
            var centralVersions = snapshot.CentralPackageManagement?.CentralVersions;
            var referencedVersions = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var group in snapshot.Projects.SelectMany(p => p.Packages).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            {
                var versions = group
                    .Select(p => !string.IsNullOrWhiteSpace(p.Version)
                        ? p.Version
                        : centralVersions is not null && centralVersions.TryGetValue(p.Name, out var cv)
                            ? cv
                            : null)
                    .Where(v => !string.IsNullOrWhiteSpace(v) && !v.Contains('*'))
                    .Select(v => v!)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                if (versions.Count > 0)
                {
                    referencedVersions[group.Key] = versions;
                }
            }

            using var client = new NuGetOrgMetadataClient();
            var metadata = await client.FetchMetadataAsync(packageIds, referencedVersions);
            snapshot = snapshot with { NuGetMetadata = metadata };
        }
    }

    var engine = new DiagnosticEngine();
    var report = engine.Analyze(snapshot, config);

    switch (options.Format)
    {
        case OutputFormat.Json:
            Console.WriteLine(JsonReporter.Format(report));
            break;
        case OutputFormat.Sarif:
            Console.WriteLine(SarifReporter.Format(report));
            break;
        case OutputFormat.Markdown:
            Console.WriteLine(MarkdownReporter.Format(report));
            break;
        default:
            TerminalReporter.Render(report);
            break;
    }

    if (report.ErrorCount > 0)
    {
        return 1;
    }

    if (options.Strict && report.WarningCount > 0)
    {
        return 1;
    }

    // In strict (CI) mode an empty scan is a failure: it usually means a wrong path.
    if (options.Strict && report.ProjectCount == 0)
    {
        Console.Error.WriteLine("Error: --strict: no .NET projects found under the target path.");
        return 1;
    }

    return 0;
}

static int RunAlign(NuGetDoctor.Models.SolutionSnapshot snapshot, CliOptions options)
{
    var aligner = new VersionAligner();
    var changes = aligner.Align(snapshot, dryRun: options.DryRun);

    if (changes.Count == 0)
    {
        AnsiConsole.MarkupLine("[green]All NuGet package versions are already aligned![/]");
        return 0;
    }

    var title = options.DryRun
        ? "[yellow]Dry-Run: Planned NuGet Version Alignments[/]"
        : "[green]Applied NuGet Version Alignments[/]";

    var table = new Table()
        .Border(TableBorder.Rounded)
        .Title(title)
        .AddColumn("Project")
        .AddColumn("Package")
        .AddColumn("Old Version")
        .AddColumn("New Version");

    foreach (var change in changes)
    {
        table.AddRow(
            Markup.Escape(change.ProjectRelativePath),
            Markup.Escape(change.PackageName),
            $"[red]{Markup.Escape(change.OldVersion)}[/]",
            $"[green]{Markup.Escape(change.NewVersion)}[/]");
    }

    AnsiConsole.Write(table);

    if (options.DryRun)
    {
        AnsiConsole.MarkupLine("[grey]No files were modified. Re-run without --dry-run to apply changes.[/]");
    }

    return 0;
}

static int RunAlignTfm(NuGetDoctor.Models.SolutionSnapshot snapshot, CliOptions options)
{
    var aligner = new TargetFrameworkAligner();
    var result = aligner.Align(snapshot, options.ToFramework, dryRun: options.DryRun);

    if (result.Target is null || (result.Changes.Count == 0 && result.Skipped.Count == 0))
    {
        var already = result.Target is null ? "" : $" on {Markup.Escape(result.Target)}";
        AnsiConsole.MarkupLine($"[green]All single-target projects are already aligned{already}![/]");
        return 0;
    }

    var reason = result.TargetWasChosenAutomatically
        ? "most common framework, newest on a tie; override with --to"
        : "set with --to";
    AnsiConsole.MarkupLine($"[bold]Target framework:[/] [green]{Markup.Escape(result.Target)}[/] [grey]({reason})[/]");
    AnsiConsole.WriteLine();

    if (result.Changes.Count > 0)
    {
        var title = options.DryRun
            ? "[yellow]Dry-Run: Planned TargetFramework Changes[/]"
            : "[green]Applied TargetFramework Changes[/]";

        var table = new Table()
            .Border(TableBorder.Rounded)
            .Title(title)
            .AddColumn("Project")
            .AddColumn("Old")
            .AddColumn("New");

        foreach (var change in result.Changes)
        {
            table.AddRow(
                Markup.Escape(change.ProjectRelativePath),
                $"[red]{Markup.Escape(change.OldFramework)}[/]",
                $"[green]{Markup.Escape(change.NewFramework)}[/]");
        }

        AnsiConsole.Write(table);
    }

    if (result.Skipped.Count > 0)
    {
        var skippedTable = new Table()
            .Border(TableBorder.Rounded)
            .Title("[yellow]Skipped (left unchanged)[/]")
            .AddColumn("Project")
            .AddColumn("Current")
            .AddColumn("Why");

        foreach (var skip in result.Skipped)
        {
            skippedTable.AddRow(
                Markup.Escape(skip.ProjectRelativePath),
                Markup.Escape(skip.CurrentFramework),
                Markup.Escape(skip.Reason));
        }

        AnsiConsole.Write(skippedTable);
    }

    if (options.DryRun && result.Changes.Count > 0)
    {
        AnsiConsole.MarkupLine("[grey]No files were modified. Re-run without --dry-run to apply changes.[/]");
    }
    else if (result.Changes.Count > 0)
    {
        AnsiConsole.MarkupLine("[grey]Run 'dotnet build' to confirm the solution still compiles on the new framework.[/]");
    }

    return 0;
}

static int RunMigrateCpm(NuGetDoctor.Models.SolutionSnapshot snapshot, CliOptions options)
{
    var migrator = new CpmMigrator();
    var result = migrator.Migrate(snapshot, dryRun: options.DryRun);

    if (result.CentralizedPackages.Count == 0)
    {
        AnsiConsole.MarkupLine("[yellow]No NuGet package references found to centralize.[/]");
        return 0;
    }

    var modeLabel = options.DryRun ? "[yellow]Dry-Run Preview[/]" : "[green]Migration Complete[/]";
    AnsiConsole.MarkupLine($"[bold cyan]Central Package Management[/] ({modeLabel})");
    AnsiConsole.MarkupLine($"  CPM File: [bold]{Markup.Escape(result.CpmFilePath)}[/]");
    AnsiConsole.MarkupLine($"  Packages Centralized: [bold]{result.CentralizedPackages.Count}[/]");
    AnsiConsole.MarkupLine($"  Projects Updated: [bold]{result.UpdatedProjectFiles.Count}[/]");

    if (result.ResolvedConflicts.Count > 0)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold yellow]Resolved Version Conflicts (picked highest SemVer):[/]");
        foreach (var conflict in result.ResolvedConflicts)
        {
            AnsiConsole.MarkupLine($"  • {Markup.Escape(conflict)}");
        }
    }

    if (options.DryRun)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[grey]No files were modified. Re-run without --dry-run to write Directory.Packages.props and update .csproj files.[/]");
    }

    return 0;
}

static int RunPrune(NuGetDoctor.Models.SolutionSnapshot snapshot, CliOptions options)
{
    var pruner = new PackagePruner();
    var result = pruner.Prune(snapshot, dryRun: options.DryRun);

    if (result.TotalRemoved == 0)
    {
        AnsiConsole.MarkupLine("[green]Nothing to prune — no unused central packages or duplicate references found![/]");
        return 0;
    }

    var title = options.DryRun
        ? "[yellow]Dry-Run: Planned Package Removals[/]"
        : "[green]Pruned Unused & Duplicate Packages[/]";

    var table = new Table()
        .Border(TableBorder.Rounded)
        .Title(title)
        .AddColumn("File")
        .AddColumn("Package")
        .AddColumn("Reason");

    foreach (var item in result.RemovedCentralPackages.Concat(result.RemovedDuplicateReferences))
    {
        table.AddRow(
            Markup.Escape(item.FilePath),
            $"[red]{Markup.Escape(item.PackageName)}[/]",
            Markup.Escape(item.Reason));
    }

    AnsiConsole.Write(table);

    if (options.DryRun)
    {
        AnsiConsole.MarkupLine("[grey]No files were modified. Re-run without --dry-run to apply changes.[/]");
    }

    return 0;
}

static void PrintHelp()
{
    Console.WriteLine("""
        NuGetDoctor — .NET Solution & NuGet Dependency Doctor

        USAGE:
          nuget-doctor [command] [path] [options]

        COMMANDS:
          check [path]          Diagnose NuGet drift, duplicates, CPM, and TFM hygiene (default)
          align [path]          Align drifted NuGet versions across .csproj files to highest SemVer
          align-tfm [path]      Align <TargetFramework> across projects (most common, or --to <tfm>)
          migrate-cpm [path]    Migrate solution to Central Package Management (Directory.Packages.props)
          prune [path]          Remove unused Directory.Packages.props entries & duplicate PackageReferences
          init [path]           Create a starter .nugetdoctor.json configuration file

        OPTIONS:
          -f, --format <fmt>    Output format for 'check': terminal | markdown | json | sarif (default: terminal)
          -c, --config <path>   Path to a .nugetdoctor.json configuration file
          --check-updates       Query NuGet.org for outdated (ND009), deprecated (ND010), & CVEs (ND011)
          --strict              Exit with code 1 on warnings as well as errors, or if no projects are found
          --to <tfm>            Target framework for 'align-tfm' (e.g. net10.0); default: most common
          --dry-run             Preview changes for 'align', 'align-tfm', 'migrate-cpm', or 'prune' without editing files
          -h, --help            Show help information
          -v, --version         Show version number

        EXAMPLES:
          nuget-doctor check .
          nuget-doctor check . --check-updates
          nuget-doctor check . --format markdown --strict
          nuget-doctor align . --dry-run
          nuget-doctor align-tfm . --dry-run
          nuget-doctor align-tfm . --to net11.0
          nuget-doctor migrate-cpm . --dry-run
          nuget-doctor prune . --dry-run
          nuget-doctor init .
        """);
}
