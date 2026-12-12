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
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Queries the official NuGet.org v3 registration API concurrently to determine
/// latest stable versions and package deprecation metadata.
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
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("NuGetDoctor/1.2.0");
            _ownsHttpClient = true;
        }
    }

    public async Task<IReadOnlyDictionary<string, NuGetPackageMetadata>> FetchMetadataAsync(
        IEnumerable<string> packageIds,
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
                var metadata = await FetchSinglePackageAsync(id, cancellationToken);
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

    private async Task<NuGetPackageMetadata?> FetchSinglePackageAsync(string packageId, CancellationToken cancellationToken)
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

        // Inspect pages from newest to oldest to quickly locate the latest listed stable version.
        var stableVersions = new List<string>();
        bool isDeprecated = false;
        string? deprecationMessage = null;
        string? alternatePackageId = null;

        for (var i = pages.GetArrayLength() - 1; i >= 0; i--)
        {
            var page = pages[i];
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

                    var listed = !catalog.TryGetProperty("listed", out var listedProp) || listedProp.GetBoolean();
                    if (!listed)
                    {
                        continue;
                    }

                    var version = catalog.TryGetProperty("version", out var verProp) ? verProp.GetString() : null;
                    if (string.IsNullOrWhiteSpace(version))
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

                // Once we found stable versions on the newest page, no need to walk older pages.
                if (stableVersions.Count > 0)
                {
                    break;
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
            AlternatePackageId: alternatePackageId);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
