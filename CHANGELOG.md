# Changelog

All notable changes to **NuGetDoctor** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - 2026-12-11

### Added
- Initial release of `NuGetDoctor` (.NET 10 Global Tool & GitHub Action).
- Diagnostic engine with 5 built-in checks (`ND001`–`ND005`): NuGet version drift, duplicate references, Central Package Management validation, Target Framework consistency & EOL warnings, and C# `<Nullable>` hygiene.
- `nuget-doctor align` command with `--dry-run` preview to align drifted NuGet package versions to the highest SemVer.
- `nuget-doctor migrate-cpm` command with `--dry-run` preview to migrate solutions to `Directory.Packages.props`.
- Terminal (`Spectre.Console`), Markdown (`$GITHUB_STEP_SUMMARY`), and JSON reporters.
- Reusable composite GitHub Action (`action.yml`).
