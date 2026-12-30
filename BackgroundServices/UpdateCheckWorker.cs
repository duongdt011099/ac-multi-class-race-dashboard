using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MulticlassRace.Configuration;
using MulticlassRace.Infrastructure;
using MulticlassRace.Services.Updates;

namespace MulticlassRace.BackgroundServices;

public class UpdateCheckWorker : BackgroundService
{
    public const string HttpClientName = "UpdateCheck";

    private const string ApiBaseUrl = "https://api.github.com";
    private const string ReleasesBaseUrl = "https://github.com";

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<UpdateCheckOptions> _options;
    private readonly UpdateStateService _stateService;
    private readonly AppVersionProvider _versionProvider;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDesktopSettings _settings;
    private readonly ILogger<UpdateCheckWorker> _logger;

    // One check at a time, so that after the pre-release setting changes the last answer is the one for its new value.
    private readonly SemaphoreSlim _checkLock = new(1, 1);

    public UpdateCheckWorker(
        IHttpClientFactory httpClientFactory,
        IOptions<UpdateCheckOptions> options,
        UpdateStateService stateService,
        AppVersionProvider versionProvider,
        IServiceScopeFactory scopeFactory,
        IDesktopSettings settings,
        ILogger<UpdateCheckWorker> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _stateService = stateService;
        _versionProvider = versionProvider;
        _scopeFactory = scopeFactory;
        _settings = settings;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = _options.Value;

        if (!options.Enabled)
        {
            _logger.LogInformation("Update checking is disabled by configuration.");
            return;
        }

        if (!options.IsConfigured)
        {
            _logger.LogWarning("Update checking is enabled but 'Owner' and 'Repository' are not configured. Skipping.");
            return;
        }

        // Every start already checked before the dashboard opened (StartupUpdater); asking GitHub again
        // straight away would only spend the unauthenticated rate limit.
        if (_stateService.Current is null)
        {
            await CheckAsync(stoppingToken);
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(options.ResolvedIntervalHours));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await CheckAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public virtual async Task CheckNowAsync(CancellationToken cancellationToken = default)
    {
        await CheckAsync(cancellationToken);
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        await _checkLock.WaitAsync(cancellationToken);

        try
        {
            await CheckCoreAsync(cancellationToken);
        }
        finally
        {
            _checkLock.Release();
        }
    }

    private async Task CheckCoreAsync(CancellationToken cancellationToken)
    {
        var checkedAt = DateTimeOffset.UtcNow;
        var currentVersion = _versionProvider.CurrentVersion;

        try
        {
            var releases = await FetchReleasesAsync(cancellationToken);

            if (releases is null)
            {
                _stateService.Set(UpdateCheckResult.Failed(
                    currentVersion,
                    checkedAt,
                    "Could not reach GitHub to check for updates.",
                    _stateService.Current));
                return;
            }

            await MarkCheckedAsync();

            var release = SelectLatest(releases, _settings.AllowPreRelease);
            var result = release is null
                ? UpdateCheckResult.UpToDate(currentVersion, currentVersion, checkedAt)
                : BuildResult(release, currentVersion, checkedAt);

            if (result.HasError)
            {
                _logger.LogInformation("Update check did not produce a comparison: {Error}", result.ErrorMessage);
            }

            _stateService.Set(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check for updates.");

            _stateService.Set(UpdateCheckResult.Failed(
                currentVersion,
                checkedAt,
                ex.Message,
                _stateService.Current) with
            {
                CouldNotConnect = IsConnectionFailure(ex)
            });
        }
    }

    // No HTTP status means the request never got an answer: offline, DNS not ready, refused or timed out.
    internal static bool IsConnectionFailure(Exception ex) =>
        ex is HttpRequestException { StatusCode: null } or TaskCanceledException or TimeoutException;

    // The whole list rather than /releases/latest: that one never returns a pre-release, and would return
    // an "-rc" release that was published without GitHub's pre-release box ticked.
    private async Task<List<GithubRelease>?> FetchReleasesAsync(CancellationToken cancellationToken)
    {
        var options = _options.Value;
        var url = $"{ApiBaseUrl}/repos/{options.Owner.Trim()}/{options.Repository.Trim()}/releases?per_page=100";

        var httpClient = _httpClientFactory.CreateClient(HttpClientName);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("EnduranceRaceDashboard", _versionProvider.CurrentVersion));

        using var response = await httpClient.SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("GitHub release check returned {StatusCode}.", (int)response.StatusCode);
            return null;
        }

        return await response.Content.ReadFromJsonAsync<List<GithubRelease>>(_jsonOptions, cancellationToken);
    }

    /// <summary>
    /// The highest version among the releases the user wants, or null when there is none. A release counts
    /// as a pre-release when its tag says so (v1.0.0-rc1) or when it is marked as one on GitHub.
    /// </summary>
    private static GithubRelease? SelectLatest(List<GithubRelease> releases, bool allowPreRelease)
    {
        // Tags that are not versions sort last, and are only picked, and reported, when there is nothing else.
        return releases
            .Where(r => !r.Draft)
            .Select(r => (Release: r, Version: ReleaseVersion.Parse(r.TagName)))
            .Where(r => allowPreRelease || !(r.Release.PreRelease || r.Version is { IsPreRelease: true }))
            .OrderByDescending(r => r.Version)
            .Select(r => r.Release)
            .FirstOrDefault();
    }

    private UpdateCheckResult BuildResult(GithubRelease release, string currentVersionText, DateTimeOffset checkedAt)
    {
        if (string.IsNullOrWhiteSpace(release.TagName))
        {
            return UpdateCheckResult.Failed(
                currentVersionText,
                checkedAt,
                "The latest GitHub release has no version tag.",
                _stateService.Current);
        }

        var currentVersion = ReleaseVersion.Parse(currentVersionText);
        var latestVersion = ReleaseVersion.Parse(release.TagName);

        if (currentVersion is null || latestVersion is null)
        {
            _logger.LogInformation(
                "Could not compare current '{Current}' against tag '{Tag}'.",
                currentVersionText,
                release.TagName);

            return UpdateCheckResult.Failed(
                currentVersionText,
                checkedAt,
                $"Could not compare version {currentVersionText} against release tag {release.TagName}.",
                _stateService.Current);
        }

        if (latestVersion.CompareTo(currentVersion) <= 0)
        {
            return UpdateCheckResult.UpToDate(currentVersionText, latestVersion.ToString(), checkedAt);
        }

        var options = _options.Value;
        var releaseUrl = string.IsNullOrWhiteSpace(release.HtmlUrl)
            ? $"{ReleasesBaseUrl}/{options.Owner.Trim()}/{options.Repository.Trim()}/releases/latest"
            : release.HtmlUrl;

        return new UpdateCheckResult(
            currentVersionText,
            latestVersion.ToString(),
            release.TagName,
            releaseUrl,
            release.Body,
            release.PublishedAt,
            SelectInstaller(release),
            true,
            checkedAt,
            null);
    }

    private ReleaseAsset? SelectInstaller(GithubRelease release)
    {
        var assets = release.Assets;

        // Without an installer the update dialog only links to the release.
        if (!Platform.PlatformContext.Features.InstallsUpdates || assets is null || assets.Count == 0)
        {
            return null;
        }

        var installerName = _options.Value.InstallerFileName?.Trim();

        var match = !string.IsNullOrWhiteSpace(installerName)
            ? assets.FirstOrDefault(a => string.Equals(a.Name?.Trim(), installerName, StringComparison.OrdinalIgnoreCase))
            : null;

        match ??= assets.FirstOrDefault(a =>
            a.Name is not null && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

        if (match is null || string.IsNullOrWhiteSpace(match.BrowserDownloadUrl))
        {
            return null;
        }

        return new ReleaseAsset(match.Name!.Trim(), match.BrowserDownloadUrl, match.Size, ParseDigest(match.Digest));
    }

    /// <summary>GitHub publishes asset digests as "sha256:&lt;hex&gt;". Anything else is treated as absent.</summary>
    internal static string? ParseDigest(string? digest)
    {
        const string prefix = "sha256:";

        if (string.IsNullOrWhiteSpace(digest) || !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var hex = digest[prefix.Length..].Trim();

        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex.ToLowerInvariant() : null;
    }

    private async Task MarkCheckedAsync()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var preferences = scope.ServiceProvider.GetRequiredService<IAppUpdatePreferenceService>();
            await preferences.MarkCheckedAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record the update check timestamp.");
        }
    }

    private sealed class GithubRelease
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("prerelease")]
        public bool PreRelease { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("assets")]
        public List<GithubReleaseAsset>? Assets { get; set; }
    }

    private sealed class GithubReleaseAsset
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("digest")]
        public string? Digest { get; set; }
    }
}
