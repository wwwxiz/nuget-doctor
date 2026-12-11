using NuGetDoctor.Models;

namespace NuGetDoctor.Diagnostics;

/// <summary>
/// Contract for a single diagnostic rule evaluated against a scanned .NET solution.
/// Implement this interface to add a new check to NuGetDoctor.
/// </summary>
public interface IDiagnosticCheck
{
    string Code { get; }
    string Name { get; }
    IEnumerable<DiagnosticIssue> Analyze(SolutionSnapshot snapshot);
}
