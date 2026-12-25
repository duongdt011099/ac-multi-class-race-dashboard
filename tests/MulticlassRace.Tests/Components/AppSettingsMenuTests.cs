using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using multi_class_race_dashboard.Components.Layout;
using MulticlassRace.BackgroundServices;
using MulticlassRace.Configuration;
using MulticlassRace.Infrastructure;
using MulticlassRace.Services.Updates;
using MulticlassRace.Tests.Support;

namespace MulticlassRace.Tests.Components;

public class AppSettingsMenuTests : LocalizedTestContext
{
    [Fact]
    public void AllowPreRelease_IsOffByDefault_AndTogglingSavesAndChecksAgain()
    {
        var settings = new FakeDesktopSettings();
        var checker = new CountingChecker(settings);
        Services.AddSingleton<IDesktopSettings>(settings);
        Services.AddSingleton<UpdateCheckWorker>(checker);

        var menu = RenderComponent<AppSettingsMenu>();
        menu.Find(".wec-settings__toggle").Click();

        AngleSharp.Dom.IElement Option() => menu.FindAll("[role=menuitemcheckbox]")
            .Single(o => o.TextContent.Contains("Allow pre-release versions"));

        Assert.Equal("false", Option().GetAttribute("aria-checked"));

        Option().Click();

        Assert.Equal("true", Option().GetAttribute("aria-checked"));
        Assert.True(settings.AllowPreRelease);
        Assert.Equal(1, checker.Calls);

        Option().Click();

        Assert.False(settings.AllowPreRelease);
        Assert.Equal(2, checker.Calls);
    }

    private sealed class CountingChecker(IDesktopSettings settings) : UpdateCheckWorker(
        null!, Options.Create(new UpdateCheckOptions()), new UpdateStateService(), new AppVersionProvider(), null!, settings,
        NullLogger<UpdateCheckWorker>.Instance)
    {
        public int Calls { get; private set; }

        public override Task CheckNowAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }
}
