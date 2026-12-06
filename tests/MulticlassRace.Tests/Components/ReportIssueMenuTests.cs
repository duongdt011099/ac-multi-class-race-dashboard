using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using multi_class_race_dashboard.Components.Layout;
using MulticlassRace.Configuration;
using MulticlassRace.Services.Preferences;
using MulticlassRace.Services.Updates;
using MulticlassRace.Tests.Support;

namespace MulticlassRace.Tests.Components;

public class ReportIssueMenuTests : LocalizedTestContext
{
    private void Register(UpdateCheckOptions options)
    {
        var path = Path.Combine(Path.GetTempPath(), "mcr-prefs-" + Guid.NewGuid().ToString("N") + ".json");
        Services.AddSingleton(Options.Create(options));
        Services.AddSingleton(new AppVersionProvider());
        Services.AddSingleton<IPreferencesStore>(
            new PreferencesStore(path, CultureInfo.GetCultureInfo("en-US"), NullLogger<PreferencesStore>.Instance));
    }

    [Fact]
    public void OpensAMenuOfGitHubIssueLinks_ThatLeaveForTheBrowser()
    {
        Register(new UpdateCheckOptions { Owner = "owner", Repository = "repo" });
        var menu = RenderComponent<ReportIssueMenu>();

        Assert.Empty(menu.FindAll(".wec-report__panel"));

        menu.Find(".wec-report__toggle").Click();

        var links = menu.FindAll("a.wec-report__option");
        Assert.Equal(3, links.Count);
        Assert.StartsWith("https://github.com/owner/repo/issues/new?labels=bug", links[0].GetAttribute("href"));
        Assert.StartsWith("https://github.com/owner/repo/issues/new?labels=enhancement", links[1].GetAttribute("href"));
        Assert.Equal("https://github.com/owner/repo/issues", links[2].GetAttribute("href"));
        Assert.All(links, link => Assert.Equal("_blank", link.GetAttribute("target")));
        Assert.Contains("Report a bug", menu.Markup);

        links[0].Click();
        Assert.Empty(menu.FindAll(".wec-report__panel"));
    }

    [Fact]
    public void RendersNothing_WhenNoRepositoryIsConfigured()
    {
        Register(new UpdateCheckOptions());

        Assert.Empty(RenderComponent<ReportIssueMenu>().Markup.Trim());
    }
}
