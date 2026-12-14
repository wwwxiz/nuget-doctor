# Changelog

All notable changes to **NuGetDoctor** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Fixed
- Scanning a folder with no `.csproj` files no longer reports "HEALTHY — Your .NET solution looks great!". The terminal and Markdown reports now say no .NET projects were found and nothing was checked, and `align`, `align-tfm`, `migrate-cpm` and `prune` say the same instead of "already aligned". With `--strict`, `check` exits 1 when no projects are found, so a wrong path in CI fails instead of passing silently.

## [1.4.1] - 2026-12-14

### Fixed
- A mistyped or unknown command no longer silently runs `check`. `nuget-doctor algin-tfm .` used to treat the typo as a path, replace it with `.`, and exit 0. It now fails with `Unknown command 'algin-tfm'` and lists the valid commands. A lone word that is neither a command nor an existing path, or a second path argument, is also rejected with a clear error (exit code 2).

## [1.4.0] - 2026-12-14

### Added
- `nuget-doctor align-tfm [path] [--to <tfm>] [--dry-run]` aligns `<TargetFramework>` across single-target projects, on the framework ND004 picks (most common, newest on a tie) or the one given with `--to`. It edits only the framework value, preserving the rest of each `.csproj` byte for byte (formatting, comments, BOM, line endings). Projects whose framework is inherited, comes from an MSBuild property, is conditional, or that multi-target are skipped and reported with the reason.

### Changed
- `ND004` (**Inconsistent target frameworks**) now names the projects that are out of line and the framework they should move to (the most common one, or the newest on a tie), and points to `align-tfm`. Its affected files list only those outlier projects instead of every project in the solution.
- Terminal and Markdown reports now show each issue's affected files (up to 5, then "and N more"); previously only SARIF output included them.

### Fixed
- Markdown reports (job summaries, PR comments) escape `<` and `>`, so text like `<TargetFramework>` is no longer hidden as HTML when GitHub renders it.

## [1.3.1] - 2026-12-14

### Fixed
- Resilient directory & file scanning (`IgnoreInaccessible = true`, skipping OS reparse points/junctions and locked files) so restricted system/container folders never crash `nuget-doctor` with `UnauthorizedAccessException`.

## [1.3.0] - 2026-12-12

### Added
- `ND011` (**Known Security Vulnerability / CVE**): Inspects NuGet.org v3 advisories for the exact referenced package versions (`--check-updates`), flagging High/Critical CVEs as Errors and Low/Moderate as Warnings with advisory links.
- **SARIF 2.1.0 Output (`--format sarif`)**: Native integration with GitHub Code Scanning (`github/codeql-action/upload-sarif@v3`).
- **Auto-Updating Pull Request Comments** in `action.yml` (`comment-pr: 'true'`) using a single `<!-- nuget-doctor-report -->` comment per PR.

## [1.2.0] - 2026-12-11

### Added
- `Directory.Build.props` inheritance in `SolutionScanner` (`<TargetFramework>`, `<Nullable>`, `<ImplicitUsings>`).
- `nuget-doctor prune [path] [--dry-run]` command to automatically remove unused `<PackageVersion>` entries (`ND006`) and deduplicate `<PackageReference>` items (`ND002`).
- Opt-in `--check-updates` flag (and `check-updates` GitHub Action input) querying the NuGet.org v3 API concurrently for `ND009` (**Outdated NuGet Package**) and `ND010` (**Deprecated NuGet Package**).

## [1.1.0] - 2026-12-11

### Added
- `ND006` (**Unused Central Package Version**): Flags dead `<PackageVersion>` entries in `Directory.Packages.props`.
- `ND007` (**Prerelease Package in Production**): Flags prerelease NuGet versions in non-test projects while allowing them in test projects.
- `ND008` (**Floating Package Version**): Flags wildcard (`*`) package versions that break reproducible builds.
- Per-repository `.nugetdoctor.json` configuration (`ignoreDiagnostics`, `ignorePackages`, `ignorePaths`) + `nuget-doctor init` and `--config <path>`.
- Automated GitHub Actions release pipeline (`.github/workflows/release.yml`) for GitHub Releases and NuGet.org publishing on version tags.

## [0.1.0] - 2026-12-11

### Added
- Initial release of `NuGetDoctor` (.NET 10 Global Tool & GitHub Action).
- Diagnostic engine with 5 built-in checks (`ND001`–`ND005`): NuGet version drift, duplicate references, Central Package Management validation, Target Framework consistency & EOL warnings, and C# `<Nullable>` hygiene.
- `nuget-doctor align` command with `--dry-run` preview to align drifted NuGet package versions to the highest SemVer.
- `nuget-doctor migrate-cpm` command with `--dry-run` preview to migrate solutions to `Directory.Packages.props`.
- Terminal (`Spectre.Console`), Markdown (`$GITHUB_STEP_SUMMARY`), and JSON reporters.
- Reusable composite GitHub Action (`action.yml`).
