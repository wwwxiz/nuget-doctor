using NuGetDoctor.Fixers;

namespace NuGetDoctor.Cli;

public enum OutputFormat
{
    Terminal,
    Markdown,
    Json,
    Sarif
}

public sealed record CliOptions(
    string Command,
    string TargetPath,
    OutputFormat Format,
    bool Strict,
    bool DryRun,
    bool ShowHelp,
    bool ShowVersion,
    string? ConfigPath = null,
    bool CheckUpdates = false,
    string? ErrorMessage = null,
    string? ToFramework = null);

/// <summary>
/// Lightweight, zero-dependency CLI argument parser for NuGetDoctor.
/// </summary>
public static class CliParser
{
    private static readonly HashSet<string> KnownCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "check",
        "align",
        "align-tfm",
        "migrate-cpm",
        "prune",
        "init"
    };

    public static CliOptions Parse(string[] args)
    {
        var command = "check";
        var targetPath = ".";
        var format = OutputFormat.Terminal;
        var strict = false;
        var dryRun = false;
        var showHelp = false;
        var showVersion = false;
        var checkUpdates = false;
        string? configPath = null;
        string? toFramework = null;
        var positionalCount = 0;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg is "-h" or "--help")
            {
                showHelp = true;
                continue;
            }

            if (arg is "-v" or "--version")
            {
                showVersion = true;
                continue;
            }

            if (arg is "--strict")
            {
                strict = true;
                continue;
            }

            if (arg is "--dry-run")
            {
                dryRun = true;
                continue;
            }

            if (arg is "--check-updates")
            {
                checkUpdates = true;
                continue;
            }

            if (arg is "-c" or "--config")
            {
                if (i + 1 >= args.Length)
                {
                    return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                        "Missing value for --config. Expected a path to a .nugetdoctor.json file.");
                }

                configPath = args[++i];
                continue;
            }

            if (arg is "--to")
            {
                if (i + 1 >= args.Length)
                {
                    return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                        "Missing value for --to. Expected a target framework such as net10.0.");
                }

                toFramework = args[++i];
                if (!TargetFrameworkAligner.IsValidFramework(toFramework))
                {
                    return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                        $"Invalid --to value '{toFramework}'. Expected a target framework such as net10.0 or net10.0-windows.");
                }

                continue;
            }

            if (arg is "-f" or "--format")
            {
                if (i + 1 >= args.Length)
                {
                    return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                        "Missing value for --format. Expected: terminal, markdown, json, or sarif.");
                }

                var formatRaw = args[++i];
                if (!Enum.TryParse<OutputFormat>(formatRaw, ignoreCase: true, out format))
                {
                    return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                        $"Invalid --format value '{formatRaw}'. Expected: terminal, markdown, json, or sarif.");
                }

                continue;
            }

            if (arg.StartsWith('-'))
            {
                return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                    $"Unknown option '{arg}'. Run `nuget-doctor --help` for usage.");
            }

            if (positionalCount == 0 && KnownCommands.Contains(arg))
            {
                command = arg.ToLowerInvariant();
                positionalCount++;
            }
            else
            {
                targetPath = arg;
                positionalCount++;
            }
        }

        if (toFramework is not null && command != "align-tfm")
        {
            return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                "--to can only be used with the 'align-tfm' command.");
        }

        return new CliOptions(command, targetPath, format, strict, dryRun, showHelp, showVersion, configPath, checkUpdates,
            ToFramework: toFramework);
    }
}
