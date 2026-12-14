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

    private const string CommandListHint =
        "Commands: check, align, align-tfm, migrate-cpm, prune, init. Run `nuget-doctor --help` for usage.";

    private static bool LooksLikeCommandName(string arg)
        => arg.Length > 0 && arg.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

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
        var commandGiven = false;
        string? pathArg = null;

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

            if (!commandGiven && pathArg is null && KnownCommands.Contains(arg))
            {
                command = arg.ToLowerInvariant();
                commandGiven = true;
            }
            else if (pathArg is null)
            {
                pathArg = arg;
                targetPath = arg;
            }
            else
            {
                // A second path-like argument used to silently replace the first, so a mistyped
                // command (`nuget-doctor algin-tfm .`) ran `check` and exited 0.
                var message = commandGiven
                    ? $"Unexpected argument '{arg}'. Only one path can be given."
                    : $"Unknown command '{pathArg}'. {CommandListHint}";
                return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates, message);
            }
        }

        // A lone unknown word that is not an existing path is almost certainly a mistyped command.
        if (!commandGiven && pathArg is not null && LooksLikeCommandName(pathArg)
            && !Directory.Exists(pathArg) && !File.Exists(pathArg))
        {
            return new CliOptions(command, targetPath, format, strict, dryRun, false, false, configPath, checkUpdates,
                $"'{pathArg}' is not a command or an existing path. {CommandListHint}");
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
