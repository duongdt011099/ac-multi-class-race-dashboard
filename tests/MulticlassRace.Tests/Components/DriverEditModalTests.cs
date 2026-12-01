using Bunit;
using multi_class_race_dashboard.Components.Features.Drivers;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Components;

public class DriverEditModalTests : PageTestContext
{
    private static readonly ClassTagModel Hypercar = new() { ClassSettingItemId = Guid.NewGuid(), ItemName = "Hypercar", SettingName = "WEC", Color = "#e10600", Order = 1 };
    private static readonly ClassTagModel Gt3 = new() { ClassSettingItemId = Guid.NewGuid(), ItemName = "GT3", SettingName = "WEC", Color = "#3fa34d", Order = 2 };

    private static readonly TeamModel Ferrari = new() { TeamId = Guid.NewGuid(), TeamName = "Ferrari", ClassTags = { Hypercar } };
    private static readonly TeamModel Porsche = new() { TeamId = Guid.NewGuid(), TeamName = "Porsche", ClassTags = { Gt3 } };

    private IRenderedComponent<DriverEditModal> Render(DriverFormModel driver) =>
        RenderComponent<DriverEditModal>(p => p
            .Add(m => m.Driver, driver)
            .Add(m => m.IsCreating, driver.TeamId is null)
            .Add(m => m.TeamOptions, new[] { Ferrari, Porsche }));

    private static DriverFormModel NewDriver(Guid? teamId = null) => new()
    {
        DriverName = "Alonso", CarDisplayName = "", Car = "", Skin = "", TeamId = teamId
    };

    private static string[] TeamChoices(IRenderedComponent<DriverEditModal> cut) =>
        cut.FindAll("#driver-team option").Select(o => o.TextContent).ToArray();

    [Fact]
    public void ClassDropdown_ListsEachTeamClassOnce()
    {
        var cut = Render(NewDriver());

        Assert.Equal(new[] { "All classes", "Hypercar", "GT3" }, cut.FindAll("#driver-class option").Select(o => o.TextContent));
        Assert.Equal(new[] { "No team", "Ferrari", "Porsche" }, TeamChoices(cut));
    }

    [Fact]
    public void ChoosingClass_ShowsOnlyItsTeams()
    {
        var cut = Render(NewDriver());

        cut.Find("#driver-class").Change(Gt3.ClassSettingItemId.ToString());

        Assert.Equal(new[] { "No team", "Porsche" }, TeamChoices(cut));
    }

    [Fact]
    public void EditingDriver_StartsOnTeamClass_AndClassChangeClearsOtherTeam()
    {
        var driver = NewDriver(Ferrari.TeamId);
        var cut = Render(driver);

        Assert.Equal(Hypercar.ClassSettingItemId.ToString(), cut.Find("#driver-class").GetAttribute("value"));
        Assert.Equal(new[] { "No team", "Ferrari" }, TeamChoices(cut));

        cut.Find("#driver-class").Change(Gt3.ClassSettingItemId.ToString());

        Assert.Null(driver.TeamId);
    }
}
