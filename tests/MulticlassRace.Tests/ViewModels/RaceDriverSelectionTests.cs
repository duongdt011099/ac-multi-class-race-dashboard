using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.ViewModels;

public class RaceDriverSelectionTests
{
    private static DriverModel Driver(string name, bool active = true) => new()
    {
        DriverId = Guid.NewGuid(),
        DriverName = name,
        CarDisplayName = "Car",
        Car = "car",
        Skin = "skin",
        IsActive = active
    };

    private static TeamModel Team(params DriverModel[] drivers) => new()
    {
        TeamId = Guid.NewGuid(),
        TeamName = "Team",
        Drivers = drivers.ToList()
    };

    [Fact]
    public void SelectingTeam_TicksAllDriversAndLeavesTheListClosed()
    {
        var team = Team(Driver("A"), Driver("B"), Driver("C"));
        var selection = new RaceDriverSelection();
        Assert.Equal("0 / 3 drivers", selection.DriverCountLabel(team));

        selection.ToggleTeam(team);

        Assert.True(selection.IsTeamSelected(team.TeamId));
        Assert.False(selection.IsExpanded(team.TeamId));
        Assert.All(team.Drivers, d => Assert.True(selection.IsDriverSelected(team, d.DriverId)));
        Assert.Equal("3 / 3 drivers", selection.DriverCountLabel(team));
        Assert.Empty(selection.ExcludedDriverIds(new[] { team }));
    }

    [Fact]
    public void AnyTeamsListOpensAndClosesFromItsButtonOnly()
    {
        var team = Team(Driver("A"));
        var selection = new RaceDriverSelection();

        selection.ToggleExpanded(team.TeamId);
        Assert.True(selection.IsExpanded(team.TeamId));

        selection.ToggleTeam(team);
        selection.ToggleTeam(team);
        Assert.True(selection.IsExpanded(team.TeamId));

        selection.ToggleExpanded(team.TeamId);
        Assert.False(selection.IsExpanded(team.TeamId));
    }

    [Fact]
    public void TickingDriverOfUnselectedTeam_EntersTeamWithOnlyThatDriver()
    {
        var a = Driver("A");
        var b = Driver("B");
        var c = Driver("C");
        var team = Team(a, b, c);
        var selection = new RaceDriverSelection();

        selection.ToggleDriver(team, b.DriverId);

        Assert.True(selection.IsTeamSelected(team.TeamId));
        Assert.True(selection.IsDriverSelected(team, b.DriverId));
        Assert.Equal("1 / 3 drivers", selection.DriverCountLabel(team));
        Assert.Equal(new HashSet<Guid> { a.DriverId, c.DriverId }, selection.ExcludedDriverIds(new[] { team }).ToHashSet());
    }

    [Fact]
    public void UntickingDriver_LeavesOnlyThatDriverOut()
    {
        var a = Driver("A");
        var b = Driver("B");
        var team = Team(a, b, Driver("C"));
        var selection = new RaceDriverSelection();
        selection.ToggleTeam(team);

        selection.ToggleDriver(team, b.DriverId);

        Assert.False(selection.IsDriverSelected(team, b.DriverId));
        Assert.True(selection.IsDriverSelected(team, a.DriverId));
        Assert.Equal("2 / 3 drivers", selection.DriverCountLabel(team));
        Assert.Equal(new[] { b.DriverId }, selection.ExcludedDriverIds(new[] { team }));

        selection.ToggleDriver(team, b.DriverId);
        Assert.Empty(selection.ExcludedDriverIds(new[] { team }));
    }

    [Fact]
    public void UntickingLastDriver_DeselectsTheTeam()
    {
        var a = Driver("A");
        var b = Driver("B");
        var team = Team(a, b);
        var selection = new RaceDriverSelection();
        selection.ToggleTeam(team);
        selection.ToggleDriver(team, a.DriverId);

        selection.ToggleDriver(team, b.DriverId);

        Assert.False(selection.IsTeamSelected(team.TeamId));
        Assert.Empty(selection.ExcludedDriverIds(new[] { team }));

        // Selecting it again starts with every driver ticked.
        selection.ToggleTeam(team);
        Assert.Equal("2 / 2 drivers", selection.DriverCountLabel(team));
    }

    [Fact]
    public void LoadedExclusions_AreKeptAndListsStartClosed()
    {
        var a = Driver("A");
        var team = Team(a, Driver("B"));
        var selection = new RaceDriverSelection(new[] { team.TeamId }, new[] { a.DriverId });

        Assert.False(selection.IsExpanded(team.TeamId));
        Assert.Equal("1 / 2 drivers", selection.DriverCountLabel(team));
    }

    [Fact]
    public void InactiveDriversAreNotListedOrCounted()
    {
        var team = Team(Driver("Zed"), Driver("Old", active: false), Driver("amy"));

        Assert.Equal(new[] { "amy", "Zed" }, RaceDriverSelection.DriversOf(team).Select(d => d.DriverName));

        var selection = new RaceDriverSelection(new[] { team.TeamId }, Array.Empty<Guid>());
        Assert.Equal("2 / 2 drivers", selection.DriverCountLabel(team));
    }

    [Fact]
    public void SetTeams_SelectsAndDeselectClearsExclusions()
    {
        var a = Driver("A");
        var one = Team(a, Driver("B"));
        var two = Team(Driver("C"));
        var selection = new RaceDriverSelection(new[] { one.TeamId }, new[] { a.DriverId });

        selection.SetTeams(new[] { one, two }, selected: true);

        Assert.True(selection.IsTeamSelected(two.TeamId));
        Assert.False(selection.IsExpanded(two.TeamId));
        Assert.Equal(new[] { a.DriverId }, selection.ExcludedDriverIds(new[] { one, two }));

        selection.SetTeams(new[] { one, two }, selected: false);

        Assert.False(selection.HasTeams);
        Assert.Empty(selection.ExcludedDriverIds(new[] { one, two }));
    }
}
