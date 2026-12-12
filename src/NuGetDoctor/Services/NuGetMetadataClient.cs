using System.Net;
using System.Text.Json;
using NuGetDoctor.Models;

namespace NuGetDoctor.Services;

/// <summary>
/// Abstraction for fetching live package metadata from NuGet.org (mockable for offline tests).
/// </summary>
public interface INuGetMetadataClient
{
    Task<IReadOnlyDictionary<string, NuGetPackageMetadata>> FetchMetadataAsync(
        IEnumerable<string> packageIds,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? referencedVersionsByPackage = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Queries the official NuGet.org v3 registration API concurrently to determine
/// latest stable versions, deprecation metadata, and per-version CVE vulnerabilities.
/// </summary>
public sealed class NuGetOrgMetadataClient : INuGetMetadataClient, IDisposable
{
    private const string RegistrationBaseUrl = "https://api.nuget.org/v3/registration5-gz-semver2/";
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public NuGetOrgMetadataClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("NuGetDoctor/1.3.0");
            _ownsHttpClient = true;
        }
    }

    public async Task<IReadOnlyDictionary<string, NuGetPackageMetadata>> FetchMetadataAsync(
        IEnumerable<string> packageIds,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? referencedVersionsByPackage = null,
        CancellationToken cancellationToken = default)
    {
        var distinctIds = packageIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var results = new Dictionary<string, NuGetPackageMetadata>(StringComparer.OrdinalIgnoreCase);
        using var throttle = new SemaphoreSlim(initialCount: 6);
        var gate = new object();

        var tasks = distinctIds.Select(async id =>
        {
            await throttle.WaitAsync(cancellationToken);
            try
            {
                IReadOnlySet<string>? targetVersions = null;
                referencedVersionsByPackage?.TryGetValue(id, out targetVersions);

                var metadata = await FetchSinglePackageAsync(id, targetVersions, cancellationToken);
                if (metadata is not null)
                {
                    lock (gate)
                    {
                        results[id] = metadata;
                    }
                }
            }
            catch
            {
                // Gracefully skip private/internal packages or transient network errors.
            }
            finally
            {
                throttle.Release();
            }
        });

        await Task.WhenAll(tasks);
        return results;
    }

    private async Task<NuGetPackageMetadata?> FetchSinglePackageAsync(
        string packageId,
        IReadOnlySet<string>? targetVersions,
        CancellationToken cancellationToken)
    {
        var url = $"{RegistrationBaseUrl}{packageId.ToLowerInvariant()}/index.json";
        using var response = await _httpClient.GetAsync(url, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (!doc.RootElement.TryGetProperty("items", out var pages) || pages.ValueKind != JsonValueKind.Array || pages.GetArrayLength() == 0)
        {
            return null;
        }

        var stableVersions = new List<string>();
        var vulnerabilitiesByVersion = new Dictionary<string, IReadOnlyList<PackageVulnerability>>(StringComparer.OrdinalIgnoreCase);
        bool isDeprecated = false;
        string? deprecationMessage = null;
        string? alternatePackageId = null;

        // Inspect pages newest-to-oldest. Always scan until we find the latest stable version,
        // AND also scan any earlier page whose [lower, upper] range covers a referenced version.
        for (var i = pages.GetArrayLength() - 1; i >= 0; i--)
        {
            var page = pages[i];
            var needLatest = stableVersions.Count == 0;
            var needForTargetVersion = PageMayContainTargetVersion(page, targetVersions);

            if (!needLatest && !needForTargetVersion)
            {
                continue;
            }

            JsonDocument? externalPageDoc = null;
            try
            {
                JsonElement entries;
                if (page.TryGetProperty("items", out var inlineItems) && inlineItems.ValueKind == JsonValueKind.Array)
                {
                    entries = inlineItems;
                }
                else if (page.TryGetProperty("@id", out var pageUrlProp) && pageUrlProp.GetString() is { Length: > 0 } pageUrl)
                {
                    using var pageResp = await _httpClient.GetAsync(pageUrl, cancellationToken);
                    if (!pageResp.IsSuccessStatusCode)
                    {
                        continue;
                    }

                    await using var pageStream = await pageResp.Content.ReadAsStreamAsync(cancellationToken);
                    externalPageDoc = await JsonDocument.ParseAsync(pageStream, cancellationToken: cancellationToken);
                    if (!externalPageDoc.RootElement.TryGetProperty("items", out entries) || entries.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }
                }
                else
                {
                    continue;
                }

                for (var j = entries.GetArrayLength() - 1; j >= 0; j--)
                {
                    if (!entries[j].TryGetProperty("catalogEntry", out var catalog))
                    {
                        continue;
                    }

                    var version = catalog.TryGetProperty("version", out var verProp) ? verProp.GetString() : null;
                    if (string.IsNullOrWhiteSpace(version))
                    {
                        continue;
                    }

                    // Extract any known security vulnerabilities for this exact version (even if unlisted).
                    if (catalog.TryGetProperty("vulnerabilities", out var vulnsProp)
                        && vulnsProp.ValueKind == JsonValueKind.Array
                        && vulnsProp.GetArrayLength() > 0)
                    {
                        var vulnList = ParseVulnerabilities(vulnsProp);
                        if (vulnList.Count > 0)
                        {
                            vulnerabilitiesByVersion[version] = vulnList;
                        }
                    }

                    var listed = !catalog.TryGetProperty("listed", out var listedProp) || listedProp.GetBoolean();
                    if (!listed)
                    {
                        continue;
                    }

                    // Check deprecation on the latest listed version.
                    if (stableVersions.Count == 0 && !isDeprecated && catalog.TryGetProperty("deprecation", out var dep) && dep.ValueKind == JsonValueKind.Object)
                    {
                        isDeprecated = true;
                        deprecationMessage = dep.TryGetProperty("message", out var msgProp) ? msgProp.GetString() : null;

                        if (string.IsNullOrWhiteSpace(deprecationMessage)
                            && dep.TryGetProperty("reasons", out var reasons)
                            && reasons.ValueKind == JsonValueKind.Array)
                        {
                            var reasonList = reasons.EnumerateArray()
                                .Select(r => r.GetString())
                                .Where(s => !string.IsNullOrWhiteSpace(s));
                            deprecationMessage = string.Join(", ", reasonList);
                        }

                        if (dep.TryGetProperty("alternatePackage", out var alt)
                            && alt.TryGetProperty("id", out var altId))
                        {
                            alternatePackageId = altId.GetString();
                        }
                    }

                    if (!version.Contains('-'))
                    {
                        stableVersions.Add(version);
                    }
                }
            }
            finally
            {
                externalPageDoc?.Dispose();
            }
        }

        var latestStable = stableVersions.Count > 0
            ? SemVerComparer.PickHighest(stableVersions)
            : null;

        return new NuGetPackageMetadata(
            PackageId: packageId,
            LatestStableVersion: latestStable,
            IsDeprecated: isDeprecated,
            DeprecationMessage: deprecationMessage,
            AlternatePackageId: alternatePackageId,
            VulnerabilitiesByVersion: vulnerabilitiesByVersion.Count > 0 ? vulnerabilitiesByVersion : null);
    }

    private static bool PageMayContainTargetVersion(JsonElement page, IReadOnlySet<string>? targetVersions)
    {
        if (targetVersions is null || targetVersions.Count == 0)
        {
            return false;
        }

        var lower = page.TryGetProperty("lower", out var lowerProp) ? lowerProp.GetString() : null;
        var upper = page.TryGetProperty("upper", out var upperProp) ? upperProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(lower) || string.IsNullOrWhiteSpace(upper))
        {
            return true;
        }

        foreach (var target in targetVersions)
        {
            if (SemVerComparer.Instance.Compare(target, lower) >= 0
                && SemVerComparer.Instance.Compare(target, upper) <= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static List<PackageVulnerability> ParseVulnerabilities(JsonElement vulnsArray)
    {
        var list = new List<PackageVulnerability>();
        foreach (var item in vulnsArray.EnumerateArray())
        {
            var rawSeverity = item.TryGetProperty("severity", out var sevProp)
                ? sevProp.ValueKind == JsonValueKind.Number
                    ? sevProp.GetInt32().ToString()
                    : sevProp.GetString()
                : null;

            var severity = rawSeverity switch
            {
                "0" => "Low",
                "1" => "Moderate",
                "2" => "High",
                "3" => "Critical",
                { Length: > 0 } s => s,
                _ => "Unknown"
            };

            var advisoryUrl = item.TryGetProperty("advisoryUrl", out var urlProp)
                ? urlProp.GetString() ?? string.Empty
                : string.Empty;

            list.Add(new PackageVulnerability(severity, advisoryUrl));
        }

        return list;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
