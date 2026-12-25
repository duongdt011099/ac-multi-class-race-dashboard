using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MulticlassRace.BackgroundServices;
using MulticlassRace.Configuration;
using MulticlassRace.Services.Browser;

namespace MulticlassRace.Services.Updates;

public sealed record WhatsNewNotes(string Version, string Markdown, string? ReleaseUrl, DateTimeOffset? PublishedAt);

/// <summary>
/// The release notes of the version that is running, for the popup shown the first time it opens after an
/// update. Which version was read is remembered with the other UI preferences rather than in the database,
/// so restoring a backup does not bring the popup back.
/// </summary>
public class WhatsNewService(
    IHttpClientFactory httpClientFactory,
    IOptions<UpdateCheckOptions> options,
    AppVersionProvider versionProvider,
    BrowserStorage storage,
    ILogger<WhatsNewService> logger)
{
    internal const string SeenVersionKey = "whatsNew.seenVersion";

    /// <summary>
    /// The notes to show, or null when they were already closed for this version or cannot be fetched. In
    /// the latter case nothing is remembered, so the next start tries again.
    /// </summary>
    public async Task<WhatsNewNotes?> GetUnseenAsync(CancellationToken cancellationToken = default)
    {
        var version = versionProvider.CurrentVersion;

        if (!options.Value.Enabled || !options.Value.IsConfigured || await storage.GetAsync(SeenVersionKey) == version)
        {
            return null;
        }

        try
        {
            // Releases are tagged with the bare version; a "v" in front is accepted too.
            var release = await FetchAsync(version, cancellationToken) ?? await FetchAsync($"v{version}", cancellationToken);

            return string.IsNullOrWhiteSpace(release?.Body)
                ? null
                : new WhatsNewNotes(version, release.Body.Trim(), release.HtmlUrl, release.PublishedAt);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            logger.LogInformation(ex, "The release notes of {Version} could not be loaded; trying again at the next start.", version);
            return null;
        }
    }

    /// <summary>Remembers that the running version's notes were closed, so they never open again.</summary>
    public Task MarkSeenAsync() => storage.SetAsync(SeenVersionKey, versionProvider.CurrentVersion);

    private async Task<Release?> FetchAsync(string tag, CancellationToken cancellationToken)
    {
        var url = $"https://api.github.com/repos/{options.Value.Owner.Trim()}/{options.Value.Repository.Trim()}/releases/tags/{Uri.EscapeDataString(tag)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("EnduranceRaceDashboard", versionProvider.CurrentVersion));

        using var response = await httpClientFactory.CreateClient(UpdateCheckWorker.HttpClientName).SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<Release>(cancellationToken);
    }

    private sealed class Release
    {
        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }
    }
}
