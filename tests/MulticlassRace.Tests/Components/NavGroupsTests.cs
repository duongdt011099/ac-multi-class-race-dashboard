using multi_class_race_dashboard.Components.Layout;

namespace MulticlassRace.Tests.Components;

public class NavGroupsTests
{
    [Theory]
    [InlineData("", "racing")]
    [InlineData("races", "racing")]
    [InlineData("quick-race", "racing")]
    [InlineData("online", "racing")]
    [InlineData("teams", "roster")]
    [InlineData("drivers?edit=3", "roster")]
    [InlineData("Achievements", "roster")]
    [InlineData("class-settings", "settings")]
    [InlineData("pointsettings", "settings")]
    [InlineData("database", "settings")]
    [InlineData("not-found", null)]
    public void ForPath_ReturnsSectionHoldingPage(string path, string? expected)
    {
        Assert.Equal(expected, NavMenu.NavGroups.ForPath(path));
    }
}
