using MulticlassRace.Configuration;
using MulticlassRace.Services.Updates;

namespace MulticlassRace.Tests.Services;

public class IssueLinksTests
{
    private static readonly UpdateCheckOptions Options = new() { Owner = " owner ", Repository = "repo" };

    [Fact]
    public void Issues_PointsAtTheConfiguredRepository()
    {
        Assert.Equal("https://github.com/owner/repo/issues", IssueLinks.Issues(Options));
    }

    [Fact]
    public void NewBugReport_PrefillsLabelTitleAndEnvironment()
    {
        var url = IssueLinks.NewBugReport(Options, "1.2.3", "vi");

        Assert.NotNull(url);
        Assert.StartsWith("https://github.com/owner/repo/issues/new?", url);

        var query = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
        Assert.Equal("bug", query["labels"]);
        Assert.Equal("[Bug] ", query["title"]);
        Assert.Contains("- App version: 1.2.3", query["body"]);
        Assert.Contains("- Language: vi", query["body"]);
        Assert.Contains("- Windows: ", query["body"]);
    }

    [Fact]
    public void NewFeatureRequest_UsesTheEnhancementLabel()
    {
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(IssueLinks.NewFeatureRequest(Options, "1.2.3")!).Query);

        Assert.Equal("enhancement", query["labels"]);
        Assert.Contains("1.2.3", query["body"]);
    }

    [Fact]
    public void Links_AreMissing_WhenTheRepositoryIsNotConfigured()
    {
        var empty = new UpdateCheckOptions();

        Assert.Null(IssueLinks.Issues(empty));
        Assert.Null(IssueLinks.NewBugReport(empty, "1.0.0", "en"));
        Assert.Null(IssueLinks.NewFeatureRequest(empty, "1.0.0"));
    }
}
