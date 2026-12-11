# Contributing to NuGetDoctor

Thank you for considering contributing to **NuGetDoctor**! Every bug report, new diagnostic check, documentation improvement, and pull request helps the `.NET` community.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)

## Local Development

```bash
# Clone the repository
git clone https://github.com/wwwxiz/nuget-doctor.git
cd nuget-doctor

# Build and run tests
dotnet build
dotnet test

# Run NuGetDoctor on itself
dotnet run --project src/NuGetDoctor -- check . --strict
```

## Adding a New Diagnostic Check (`ND006+`)

NuGetDoctor is designed so adding a new check takes just a few lines of C#:

1. Implement `IDiagnosticCheck` in `src/NuGetDoctor/Diagnostics/BuiltInChecks.cs` (or a new file under `src/NuGetDoctor/Diagnostics/`).
2. Register the new check in `DiagnosticEngine.CreateDefaultChecks()`.
3. Add unit tests in `tests/NuGetDoctor.Tests/DiagnosticsTests.cs`.
4. Document the new diagnostic code in `README.md`.

## Pull Request Checklist

- [ ] `dotnet build -c Release` succeeds with 0 warnings.
- [ ] `dotnet test` passes all existing and newly added xUnit tests.
- [ ] `dotnet run --project src/NuGetDoctor -- check . --strict` passes cleanly.
- [ ] Code follows `.editorconfig` formatting conventions.
