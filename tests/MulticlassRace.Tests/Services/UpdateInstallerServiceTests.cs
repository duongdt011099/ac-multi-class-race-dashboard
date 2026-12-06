using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MulticlassRace.BackgroundServices;
using MulticlassRace.Configuration;
using MulticlassRace.Services.Updates;

namespace MulticlassRace.Tests.Services;

public sealed class UpdateInstallerServiceTests : IDisposable
{
    private const string Url = "https://github.com/owner/repo/releases/download/v2.0.0/Setup.exe";

    private static readonly byte[] Payload = [1, 2, 3, 4, 5, 6, 7, 8];

    private readonly string _work = Path.Combine(Path.GetTempPath(), "uis-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeEnvironment _environment = new();
    private readonly FakeLifetime _lifetime = new();
    private readonly UpdateCheckOptions _options = new() { Owner = "owner", Repository = "repo" };

    public void Dispose()
    {
        if (Directory.Exists(_work))
        {
            Directory.Delete(_work, recursive: true);
        }
    }

    [Fact]
    public async Task Download_WithMatchingChecksum_BecomesReady()
    {
        var service = Create(Payload);

        await service.DownloadAsync(Update(Hash(Payload)));

        Assert.Equal(UpdateInstallPhase.Ready, service.Phase);
        Assert.Equal(100, service.ProgressPercent);
        Assert.Null(service.Error);
    }

    [Fact]
    public async Task Download_WithWrongChecksum_FailsAndKeepsNoFile()
    {
        var service = Create(Payload);

        await service.DownloadAsync(Update(Hash([9, 9, 9])));

        Assert.Equal(UpdateInstallPhase.Failed, service.Phase);
        Assert.Contains("checksum", service.Error);
        Assert.Empty(Directory.EnumerateFiles(_work, "*", SearchOption.AllDirectories));
        Assert.False(service.TryInstall(out _));
    }

    [Fact]
    public async Task Download_WithoutPublishedChecksum_RefusesToRunAnything()
    {
        var service = Create(Payload);

        await service.DownloadAsync(Update(null));

        Assert.Equal(UpdateInstallPhase.Failed, service.Phase);
        Assert.Contains("checksum", service.Error);
    }

    [Fact]
    public async Task Download_ServerError_FailsWithoutThrowing()
    {
        var service = Create(Payload, HttpStatusCode.NotFound);

        await service.DownloadAsync(Update(Hash(Payload)));

        Assert.Equal(UpdateInstallPhase.Failed, service.Phase);
    }

    [Theory]
    [InlineData("https://evil.example.com/owner/repo/releases/download/v2/Setup.exe")]
    [InlineData("http://github.com/owner/repo/releases/download/v2/Setup.exe")]
    [InlineData("https://github.com/someone/else/releases/download/v2/Setup.exe")]
    public void ValidateAsset_RejectsForeignUrls(string url)
    {
        var asset = new ReleaseAsset("Setup.exe", url, 8, Hash(Payload));

        Assert.NotNull(UpdateInstallerService.ValidateAsset(asset, _options));
    }

    [Fact]
    public void ValidateAsset_RejectsPathLikeNames()
    {
        var asset = new ReleaseAsset(@"..\Setup.exe", Url, 8, Hash(Payload));

        Assert.NotNull(UpdateInstallerService.ValidateAsset(asset, _options));
    }

    [Fact]
    public async Task TryInstall_WhenReady_LaunchesInstallerAndStopsApp()
    {
        var service = Create(Payload);
        await service.DownloadAsync(Update(Hash(Payload)));

        var started = service.TryInstall(out var error);

        Assert.True(started, error);
        Assert.True(_lifetime.StopRequested);
        Assert.EndsWith("Setup.exe", _environment.LaunchedPath);
        Assert.Contains("/SILENT", _environment.LaunchedArguments);
        Assert.Contains("/RELAUNCH=1", _environment.LaunchedArguments);
    }

    [Fact]
    public async Task TryInstall_WhileGameRunning_DoesNothing()
    {
        var service = Create(Payload);
        await service.DownloadAsync(Update(Hash(Payload)));
        _environment.GameRunning = true;

        var started = service.TryInstall(out var error);

        Assert.False(started);
        Assert.Contains("Assetto Corsa", error);
        Assert.False(_lifetime.StopRequested);
        Assert.Null(_environment.LaunchedPath);
    }

    [Fact]
    public async Task TryInstall_WithLegacyService_DoesNothing()
    {
        var service = Create(Payload);
        await service.DownloadAsync(Update(Hash(Payload)));
        _environment.LegacyService = true;

        Assert.False(service.TryInstall(out var error));
        Assert.Contains("service", error);
        Assert.False(_lifetime.StopRequested);
    }

    [Fact]
    public void TryInstall_BeforeDownload_IsRefused()
    {
        var service = Create(Payload);

        Assert.False(service.TryInstall(out _));
        Assert.False(_lifetime.StopRequested);
    }

    [Fact]
    public void BuildInstallerArguments_KeepsInstallFolderAndGameFolderQuoted()
    {
        var args = UpdateInstallerService.BuildInstallerArguments(@"C:\Apps\Race Dash\", @"D:\Steam\Assetto Corsa");

        Assert.Contains(@"/DIR=""C:\Apps\Race Dash""", args);
        Assert.Contains(@"/ACFOLDER=""D:\Steam\Assetto Corsa""", args);
    }

    [Fact]
    public void BuildInstallerArguments_RunsSilentlyAndRelaunches()
    {
        var args = UpdateInstallerService.BuildInstallerArguments(@"C:\Apps\Race", null);

        Assert.Contains("/SILENT", args);
        Assert.Contains("/RELAUNCH=1", args);
        Assert.DoesNotContain("/OPEN=0", args);
    }

    [Fact]
    public void BuildInstallerArguments_KeepsBackgroundStartInTray()
    {
        var args = UpdateInstallerService.BuildInstallerArguments(@"C:\Apps\Race", null, openDashboard: false);

        Assert.Contains("/OPEN=0", args);
    }

    [Fact]
    public async Task TryLaunchInstaller_LaunchesWithoutStoppingApp()
    {
        var service = Create(Payload);
        await service.DownloadAsync(Update(Hash(Payload)));

        Assert.True(service.TryLaunchInstaller(openDashboard: false, out var error), error);
        Assert.False(_lifetime.StopRequested);
    }

    [Fact]
    public void BuildInstallerArguments_OmitsGameFolderWhenUnknown()
    {
        var args = UpdateInstallerService.BuildInstallerArguments(@"C:\Apps\Race", null);

        Assert.DoesNotContain("/ACFOLDER", args);
    }

    [Theory]
    [InlineData("sha256:" + "ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12", "ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12")]
    [InlineData("SHA256:AB12CD34EF56AB12CD34EF56AB12CD34EF56AB12CD34EF56AB12CD34EF56AB12", "ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12")]
    [InlineData("sha1:abc", null)]
    [InlineData("sha256:short", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseDigest_AcceptsOnlyWellFormedSha256(string? digest, string? expected)
    {
        Assert.Equal(expected, UpdateCheckWorker.ParseDigest(digest));
    }

    [Fact]
    public async Task StartupUpdate_WithNewerRelease_DownloadsAndLaunchesInstaller()
    {
        var progress = new FakeProgress();

        var installing = await CreateStartupUpdater(Update(Hash(Payload))).RunAsync(progress, openDashboard: false);

        Assert.True(installing);
        Assert.NotNull(_environment.LaunchedPath);
        Assert.Contains("/OPEN=0", _environment.LaunchedArguments);
        Assert.True(progress.Revealed);
        Assert.False(_lifetime.StopRequested);
    }

    [Fact]
    public async Task StartupUpdate_WhenUpToDate_StartsWithoutShowingAnything()
    {
        var progress = new FakeProgress();
        var upToDate = UpdateCheckResult.UpToDate("2.0.0", "2.0.0", DateTimeOffset.UtcNow);

        Assert.False(await CreateStartupUpdater(upToDate).RunAsync(progress, openDashboard: false));
        Assert.Null(_environment.LaunchedPath);
        Assert.False(progress.Revealed);
    }

    [Fact]
    public async Task StartupUpdate_WithBadChecksum_StartsCurrentVersion()
    {
        Assert.False(await CreateStartupUpdater(Update(Hash([9, 9]))).RunAsync(new FakeProgress(), openDashboard: true));
        Assert.Null(_environment.LaunchedPath);
    }

    [Fact]
    public async Task StartupUpdate_WhileGameRunning_IsPostponed()
    {
        _environment.GameRunning = true;

        Assert.False(await CreateStartupUpdater(Update(Hash(Payload))).RunAsync(new FakeProgress(), openDashboard: true));
        Assert.Null(_environment.LaunchedPath);
    }

    [Fact]
    public async Task StartupUpdate_AtSignIn_RetriesUntilGitHubIsReachable()
    {
        var progress = new FakeProgress();
        var checker = CreateStartupUpdater(Update(Hash(Payload)), offlineChecks: 3, out var calls);

        Assert.True(await checker.RunAsync(progress, openDashboard: false));
        Assert.Equal(4, calls());
        Assert.NotNull(_environment.LaunchedPath);
        Assert.True(progress.Revealed);
    }

    [Fact]
    public async Task StartupUpdate_AtSignIn_GivesUpWhenStillOfflineAfterTheWindow()
    {
        var checker = CreateStartupUpdater(Update(Hash(Payload)), offlineChecks: int.MaxValue, out var calls,
            retryWindow: TimeSpan.FromMilliseconds(50));

        Assert.False(await checker.RunAsync(new FakeProgress(), openDashboard: false));
        Assert.True(calls() > 1);
        Assert.Null(_environment.LaunchedPath);
    }

    [Fact]
    public async Task StartupUpdate_OpenedByTheUser_DoesNotWaitForTheNetwork()
    {
        var checker = CreateStartupUpdater(Update(Hash(Payload)), offlineChecks: 3, out var calls);

        Assert.False(await checker.RunAsync(new FakeProgress(), openDashboard: true));
        Assert.Equal(1, calls());
        Assert.Null(_environment.LaunchedPath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConnectionFailure_IsOnlyARequestThatGotNoAnswer(bool connectionLevel)
    {
        var ex = connectionLevel
            ? new HttpRequestException("No such host is known.")
            : new HttpRequestException("Forbidden", null, HttpStatusCode.Forbidden);

        Assert.Equal(connectionLevel, UpdateCheckWorker.IsConnectionFailure(ex));
    }

    private StartupUpdater CreateStartupUpdater(UpdateCheckResult result)
    {
        var state = new UpdateStateService();
        var installer = new UpdateInstallerService(
            new FakeHttpClientFactory(Payload, HttpStatusCode.OK),
            Options.Create(_options),
            state,
            new AppVersionProvider(),
            _environment,
            _lifetime,
            NullLogger<UpdateInstallerService>.Instance,
            _work,
            @"C:\Apps\Race");

        return new StartupUpdater(
            new FixedResultChecker(state, result, Options.Create(_options)),
            state,
            installer,
            _environment,
            Options.Create(_options),
            NullLogger<StartupUpdater>.Instance)
        {
            Pause = TimeSpan.Zero
        };
    }

    private StartupUpdater CreateStartupUpdater(UpdateCheckResult result, int offlineChecks, out Func<int> calls,
        TimeSpan? retryWindow = null)
    {
        var state = new UpdateStateService();
        var installer = new UpdateInstallerService(
            new FakeHttpClientFactory(Payload, HttpStatusCode.OK),
            Options.Create(_options),
            state,
            new AppVersionProvider(),
            _environment,
            _lifetime,
            NullLogger<UpdateInstallerService>.Instance,
            _work,
            @"C:\Apps\Race");
        var checker = new OfflineThenResultChecker(state, result, offlineChecks, Options.Create(_options));
        calls = () => checker.Calls;

        return new StartupUpdater(checker, state, installer, _environment, Options.Create(_options), NullLogger<StartupUpdater>.Instance)
        {
            Pause = TimeSpan.Zero,
            OfflineRetryDelay = TimeSpan.FromMilliseconds(1),
            OfflineRetryWindow = retryWindow ?? TimeSpan.FromSeconds(30)
        };
    }

    private sealed class OfflineThenResultChecker(
        UpdateStateService state, UpdateCheckResult result, int offlineChecks, IOptions<UpdateCheckOptions> options)
        : UpdateCheckWorker(null!, options, state, new AppVersionProvider(), null!, NullLogger<UpdateCheckWorker>.Instance)
    {
        public int Calls { get; private set; }

        public override Task CheckNowAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            state.Set(Calls <= offlineChecks
                ? UpdateCheckResult.Failed("1.0.0", DateTimeOffset.UtcNow, "No such host is known.", null) with { CouldNotConnect = true }
                : result);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedResultChecker(UpdateStateService state, UpdateCheckResult result, IOptions<UpdateCheckOptions> options)
        : UpdateCheckWorker(null!, options, state, new AppVersionProvider(), null!, NullLogger<UpdateCheckWorker>.Instance)
    {
        public override Task CheckNowAsync(CancellationToken cancellationToken = default)
        {
            state.Set(result);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProgress : IStartupProgress
    {
        public bool Revealed { get; private set; }

        public void Report(string status, int? percent = null, string? detail = null)
        {
        }

        public void Reveal() => Revealed = true;
    }

    private UpdateInstallerService Create(byte[] body, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new UpdateInstallerService(
            new FakeHttpClientFactory(body, status),
            Options.Create(_options),
            new UpdateStateService(),
            new AppVersionProvider(),
            _environment,
            _lifetime,
            NullLogger<UpdateInstallerService>.Instance,
            _work,
            @"C:\Apps\Race");
    }

    private static UpdateCheckResult Update(string? sha256)
    {
        return new UpdateCheckResult(
            "1.0.0",
            "2.0.0",
            "v2.0.0",
            "https://github.com/owner/repo/releases/tag/v2.0.0",
            null,
            null,
            new ReleaseAsset("Setup.exe", Url, Payload.Length, sha256),
            true,
            DateTimeOffset.UtcNow,
            null);
    }

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private sealed class FakeEnvironment : IUpdateInstallerEnvironment
    {
        public bool GameRunning { get; set; }
        public bool LegacyService { get; set; }
        public string? LaunchedPath { get; private set; }
        public string? LaunchedArguments { get; private set; }

        public bool IsGameRunning() => GameRunning;
        public bool HasLegacyService() => LegacyService;

        public void Launch(string installerPath, string arguments)
        {
            LaunchedPath = installerPath;
            LaunchedArguments = arguments;
        }
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public bool StopRequested { get; private set; }
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => StopRequested = true;
    }

    private sealed class FakeHttpClientFactory(byte[] body, HttpStatusCode status) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new FakeHandler(body, status));
    }

    private sealed class FakeHandler(byte[] body, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body), RequestMessage = request });
        }
    }
}
