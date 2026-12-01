using Bunit;
using multi_class_race_dashboard.Components.Features.Teams;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Components;

public class TeamDriverListTests : PageTestContext
{
    [Fact]
    public void RemovedDriver_CanBeFoundAndAddedBackBeforeSaving()
    {
        var teamId = Guid.NewGuid();
        var member = FakeDriverService.Driver("Antonio Giovinazzi", teamId, "Ferrari");
        DriverService.Drivers.Add(member);
        DriverService.Drivers.Add(FakeDriverService.Driver("Free Driver"));
        var drivers = new List<DriverModel> { member };
        var cut = RenderComponent<TeamDriverList>(p => p.Add(m => m.Drivers, drivers));

        cut.Find(".wec-drivers__remove").Click();
        cut.Find(".wec-drivers__add").Click();
        cut.Find(".wec-drivers__searchbox input").Input("giovi");

        cut.WaitForAssertion(() =>
            Assert.Equal("Antonio Giovinazzi", cut.Find(".wec-drivers__result-name").TextContent));

        cut.Find(".wec-drivers__result").Click();

        Assert.Equal(new[] { member }, drivers);
    }
}
