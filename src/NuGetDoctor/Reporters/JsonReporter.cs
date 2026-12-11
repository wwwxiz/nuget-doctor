using System.Text.Json;
using System.Text.Json.Serialization;
using NuGetDoctor.Models;

namespace NuGetDoctor.Reporters;

/// <summary>
/// Serializes a <see cref="DiagnosticReport"/> to indented JSON for CI pipelines.
/// </summary>
public static class JsonReporter
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Format(DiagnosticReport report)
        => JsonSerializer.Serialize(report, SerializerOptions);
}
