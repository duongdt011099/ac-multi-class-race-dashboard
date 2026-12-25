using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MulticlassRace.Configuration;
using MulticlassRace.Services.Browser;
using MulticlassRace.Services.Updates;
using MulticlassRace.Tests.Support;
using multi_class_race_dashboard.Components;

namespace MulticlassRace.Tests.Components;

public sealed class WhatsNewPopupTests : LocalizedTestContext
{
    private static readonly string Version = new AppVersionProvider().CurrentVersion;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "whats-new-" + Guid.NewGuid().ToString("N"));
    private readonly FakeGitHub _gitHub = new();

    public WhatsNewPopupTests() => Services.AddSingleton(NewService());

    // Each one reads the preferences file anew, like the next start of the app does.
    private WhatsNewService NewService() => new(
        _gitHub,
        Options.Create(new UpdateCheckOptions { Owner = "owner", Repository = "repo" }),
        new AppVersionProvider(),
        new BrowserStorage(Path.Combine(_folder, "preferences.json")),
        NullLogger<WhatsNewService>.Instance);

    [Fact]
    public async Task AfterAnUpdate_ShowsTheNotesOnce()
    {
        var cut = RenderComponent<WhatsNewPopup>();

        cut.WaitForAssertion(() => Assert.Contains("Faster pit stops", cut.Find(".wec-update__notes").TextContent));
        Assert.Contains(Version, cut.Find(".wec-modal__header").TextContent);
        Assert.EndsWith($"/repos/owner/repo/releases/tags/{Version}", _gitHub.LastUrl);

        cut.Find(".wec-modal__btn--primary").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));
        Assert.Null(await NewService().GetUnseenAsync());
    }

    [Fact]
    public async Task ANewerVersionThanTheOneSeen_ShowsAgain()
    {
        await new BrowserStorage(Path.Combine(_folder, "preferences.json")).SetAsync(WhatsNewService.SeenVersionKey, "0.0.1");

        Assert.NotNull(await NewService().GetUnseenAsync());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task WithoutNotes_ShowsNothingAndTriesAgainNextStart(HttpStatusCode status)
    {
        _gitHub.Status = status;
        Assert.Null(await NewService().GetUnseenAsync());

        _gitHub.Status = HttpStatusCode.OK;
        Assert.NotNull(await NewService().GetUnseenAsync());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }

        base.Dispose(disposing);
    }

    private sealed class FakeGitHub : HttpMessageHandler, IHttpClientFactory
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public string LastUrl { get; private set; } = string.Empty;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUrl = request.RequestUri!.ToString();
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent("""{"html_url":"https://github.com/owner/repo","body":"- Faster pit stops","published_at":"2026-12-18T10:00:00Z"}""")
            });
        }
    }
}
