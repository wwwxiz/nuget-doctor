# 🩺 NuGetDoctor

[![CI](https://github.com/wwwxiz/nuget-doctor/actions/workflows/ci.yml/badge.svg)](https://github.com/wwwxiz/nuget-doctor/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Wwwxiz.NuGetDoctor.svg)](https://www.nuget.org/packages/Wwwxiz.NuGetDoctor)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Wwwxiz.NuGetDoctor.svg)](https://www.nuget.org/packages/Wwwxiz.NuGetDoctor)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)

**NuGetDoctor** is a fast, zero-config **.NET Global Tool** and **GitHub Action** that diagnoses `.NET` solution dependency issues and safely migrates multi-project solutions to **Central Package Management (`Directory.Packages.props`)**.

![NuGetDoctor Terminal Demo](docs/demo.svg)

> **Try it right now** on the included sample solution:
> ```bash
> nuget-doctor check ./samples/drifted-solution
> nuget-doctor migrate-cpm ./samples/drifted-solution --dry-run
> ```

## Why NuGetDoctor?

Multi-project C# solutions often accumulate subtle dependency problems over time:
- **Version drift** (`ProjectA` references `Serilog 3.1.1`, `ProjectB` references `4.0.0`)
- **Duplicate `<PackageReference>` items** inside the same `.csproj`
- **Mixed or End-of-Life `<TargetFramework>` versions** (`net6.0`, `net8.0`, `net10.0`)
- **Tedious manual CPM migration** (editing every `.csproj` and resolving conflicts by hand)

NuGetDoctor catches these in milliseconds—locally or in CI—and can fix them automatically with safe `--dry-run` previews.

---

## Quick Start

### Install as a .NET Global Tool
```bash
dotnet tool install -g Wwwxiz.NuGetDoctor
```

### Run Diagnostics (`check`)
```bash
# Pretty terminal report (offline & instant)
nuget-doctor check .

# Include live NuGet.org outdated (ND009) & deprecated (ND010) checks
nuget-doctor check . --check-updates

# Fail CI on warnings as well as errors (and when no .NET projects are found)
nuget-doctor check . --strict

# Output Markdown, JSON, or SARIF 2.1.0 (for GitHub Code Scanning)
nuget-doctor check . --format markdown
nuget-doctor check . --format json
nuget-doctor check . --format sarif > nuget-doctor.sarif
```

### Align Drifted Versions (`align`)
```bash
# Preview version alignments without editing files
nuget-doctor align . --dry-run

# Apply alignments (picks highest SemVer for each drifted package)
nuget-doctor align .
```

### Align Target Frameworks (`align-tfm`)
```bash
# Preview which projects move to the solution's most common <TargetFramework>
nuget-doctor align-tfm . --dry-run

# Apply (newest framework wins on a tie)
nuget-doctor align-tfm .

# Or move every single-target project to a framework you choose
nuget-doctor align-tfm . --to net11.0
```

`align-tfm` only edits a `<TargetFramework>` written directly in a `.csproj`, and changes nothing else in the file. Projects that inherit their framework from `Directory.Build.props`, set it through an MSBuild property or a condition, or multi-target with `<TargetFrameworks>` are listed as skipped with the reason, and left for you to change.

### Migrate to Central Package Management (`migrate-cpm`)
```bash
# Preview Directory.Packages.props creation & .csproj cleanup
nuget-doctor migrate-cpm . --dry-run

# Apply migration
nuget-doctor migrate-cpm .
```

#### What `migrate-cpm` Changes (Before → After)

```diff
<!-- src/BillingWorker/BillingWorker.csproj -->
 <ItemGroup>
-  <PackageReference Include="Serilog" Version="3.1.1" />
-  <PackageReference Include="Newtonsoft.Json" Version="13.0.*" />
+  <PackageReference Include="Serilog" />
+  <PackageReference Include="Newtonsoft.Json" />
 </ItemGroup>
```

And generates a clean, alphabetically sorted **`Directory.Packages.props`** at your solution root (automatically resolving conflicts to the highest SemVer):

```xml
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="Newtonsoft.Json" Version="13.0.*" />
    <PackageVersion Include="Polly" Version="8.5.0-beta.1" />
    <PackageVersion Include="Serilog" Version="4.2.0" />
  </ItemGroup>
</Project>
```

### Prune Unused & Duplicate Packages (`prune`)
```bash
# Preview unused Directory.Packages.props entries & duplicate PackageReferences
nuget-doctor prune . --dry-run

# Apply cleanup
nuget-doctor prune .
```

---

## GitHub Action Usage

Add NuGetDoctor to any `.NET` repository's `.github/workflows/` to post a Markdown dependency health report directly to your **GitHub Actions Job Summary**:

```yaml
name: NuGet Health Check

on: [push, pull_request]

jobs:
  nuget-doctor:
    runs-on: ubuntu-latest
    permissions:
      contents: read
      pull-requests: write # only needed if comment-pr is 'true'
    steps:
      - uses: actions/checkout@v4
      - uses: wwwxiz/nuget-doctor@v1
        with:
          path: '.'
          strict: 'false'
          check-updates: 'true'
          write-summary: 'true'
          comment-pr: 'true'
```

### GitHub Code Scanning (SARIF 2.1.0)

Upload `NuGetDoctor` findings (including `ND011` CVEs) directly into GitHub's **Security → Code Scanning** tab:

```yaml
- name: Run NuGetDoctor (SARIF)
  run: nuget-doctor check . --check-updates --format sarif > nuget-doctor.sarif
  continue-on-error: true

- name: Upload SARIF to GitHub Security
  uses: github/codeql-action/upload-sarif@v3
  with:
    sarif_file: nuget-doctor.sarif
```

---

## Built-in Diagnostics

| Code | Name | Severity | Description |
| --- | --- | --- | --- |
| `ND001` | NuGet Version Drift | Error | Flags packages referenced with multiple different versions across `.csproj` files. |
| `ND002` | Duplicate Package Reference | Warning | Flags duplicate `<PackageReference>` entries inside the same `.csproj`. |
| `ND003` | Central Package Management | Info / Error | Recommends CPM for multi-project solutions, and catches inline `Version` conflicts (`NU1008`) or missing `<PackageVersion>` entries when CPM is enabled. |
| `ND004` | Target Framework Consistency | Warning | Flags inconsistent `<TargetFramework>` versions across projects (naming the projects out of line) and warns on End-of-Life `.NET` versions. Fix with `align-tfm`. |
| `ND005` | C# Project Hygiene | Info | Flags projects missing `<Nullable>enable</Nullable>`. |
| `ND006` | Unused Central Package Version | Warning | Flags `<PackageVersion>` entries in `Directory.Packages.props` not referenced by any project. |
| `ND007` | Prerelease Package in Production | Warning | Flags prerelease (`-alpha`, `-beta`, `-rc`, `-preview`) packages in non-test projects. |
| `ND008` | Floating Package Version | Warning | Flags wildcard versions (`*`, `8.0.*`) that break reproducible builds. |
| `ND009` | Outdated NuGet Package | Info | *(Opt-in `--check-updates`)* Queries NuGet.org to flag packages with a newer stable version available. |
| `ND010` | Deprecated NuGet Package | Warning | *(Opt-in `--check-updates`)* Queries NuGet.org to flag deprecated packages and show recommended replacements. |
| `ND011` | Known Security Vulnerability | Error / Warning | *(Opt-in `--check-updates`)* Queries NuGet.org CVE advisories for your exact package versions (High/Critical = Error, Low/Moderate = Warning). |

---

## Configuration (`.nugetdoctor.json`)

Generate a starter configuration file in your repository root:

```bash
nuget-doctor init .
```

Example `.nugetdoctor.json`:

```json
{
  "ignoreDiagnostics": ["ND005"],
  "ignorePackages": ["MyCompany.*"],
  "ignorePaths": ["samples"]
}
```

You can also pass a custom path via `--config path/to/.nugetdoctor.json`.

---

## Contributing

Contributions are warmly welcomed—especially new diagnostic checks (`ND006+`)! See [CONTRIBUTING.md](CONTRIBUTING.md) for local setup and how to add a new `IDiagnosticCheck`.

## Security

Please see [SECURITY.md](SECURITY.md) for how to report security issues.

## License

MIT © [wwwxiz](LICENSE)
