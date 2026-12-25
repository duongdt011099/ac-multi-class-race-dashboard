using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MulticlassRace.BackgroundServices;
using MulticlassRace.Configuration;
using MulticlassRace.Services.Updates;
using MulticlassRace.Tests.Support;

namespace MulticlassRace.Tests.Services;

/// <summary>Which release the update check offers. Versions start at 900 so they are always newer than the app's own.</summary>
public class UpdateCheckWorkerTests
{
    [Theory]
    [InlineData(false, "v900.0.0")]
    [InlineData(true, "v901.0.0-rc2")]
    public async Task PreReleases_AreOnlyOfferedWhenAllowed(bool allowed, string expectedTag)
    {
        var result = await CheckAsync(allowed,
            Release("v901.0.0-rc1", preRelease: true),
            Release("v901.0.0-rc2", preRelease: true),
            Release("v900.0.0"));

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(expectedTag, result.TagName);
        Assert.Equal(expectedTag[1..], result.LatestVersion);
    }

    [Theory]
    [InlineData("v901.0.0-rc1", false)] // The box on GitHub was forgotten.
    [InlineData("v901.0.0", true)] // The suffix was forgotten.
    public async Task PreRelease_IsRecognisedByTagOrByGitHubFlag(string tag, bool flagged)
    {
        var result = await CheckAsync(false, Release(tag, flagged), Release("v900.0.0"));

        Assert.Equal("v900.0.0", result.TagName);
    }

    [Fact]
    public async Task OnlyPreReleases_WhenNotAllowed_IsUpToDate()
    {
        var result = await CheckAsync(false, Release("v901.0.0-rc1", preRelease: true));

        Assert.False(result.IsUpdateAvailable);
        Assert.False(result.HasError);
    }

    [Fact]
    public async Task FinalRelease_WinsOverItsReleaseCandidates()
    {
        var result = await CheckAsync(true, Release("v901.0.0-rc9", preRelease: true), Release("v901.0.0"));

        Assert.Equal("v901.0.0", result.TagName);
    }

    [Fact]
    public async Task TagsThatAreNotVersions_AreSkipped()
    {
        var result = await CheckAsync(true, Release("nightly"), Release("v900.0.0"));

        Assert.Equal("v900.0.0", result.TagName);
    }

    [Theory]
    [InlineData("1.0.0-rc1", "1.0.0")]
    [InlineData("1.0.0-rc1", "v1.0.0-rc2")]
    [InlineData("1.0.0-rc9", "1.0.0-rc10")]
    [InlineData("1.0.0", "1.0.1-rc1")]
    [InlineData("2.0.7.2", "2.0.7.3-rc1")]
    [InlineData("2.0.7.3-rc1+abcdef", "2.0.7.3")]
    public void ReleaseVersion_Orders(string older, string newer)
    {
        Assert.True(ReleaseVersion.Parse(older)!.CompareTo(ReleaseVersion.Parse(newer)) < 0);
        Assert.True(ReleaseVersion.Parse(newer)!.CompareTo(ReleaseVersion.Parse(older)) > 0);
    }

    [Theory]
    [InlineData("v1.0.0-rc1", "1.0.0-rc1")]
    [InlineData("2.0.7.2", "2.0.7.2")]
    [InlineData("2.0", "2.0.0")]
    [InlineData("nightly", null)]
    [InlineData(null, null)]
    public void ReleaseVersion_Formats(string? tag, string? expected)
        => Assert.Equal(expected, ReleaseVersion.Parse(tag)?.ToString());

    private static string Release(string tag, bool preRelease = false) =>
        $$"""{ "tag_name": "{{tag}}", "prerelease": {{(preRelease ? "true" : "false")}}, "draft": false, "published_at": "2026-12-01T00:00:00Z", "assets": [] }""";

    private static async Task<UpdateCheckResult> CheckAsync(bool allowPreRelease, params string[] releases)
    {
        var state = new UpdateStateService();
        using var services = new ServiceCollection().BuildServiceProvider();
        using var worker = new UpdateCheckWorker(
            new FakeGitHub($"[{string.Join(',', releases)}]"),
            Options.Create(new UpdateCheckOptions { Owner = "owner", Repository = "repo" }),
            state,
            new AppVersionProvider(),
            services.GetRequiredService<IServiceScopeFactory>(),
            new FakeDesktopSettings { AllowPreRelease = allowPreRelease },
            NullLogger<UpdateCheckWorker>.Instance);

        await worker.CheckNowAsync();

        return state.Current!;
    }

    private sealed class FakeGitHub(string json) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/repos/owner/repo/releases", request.RequestUri!.AbsolutePath);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
