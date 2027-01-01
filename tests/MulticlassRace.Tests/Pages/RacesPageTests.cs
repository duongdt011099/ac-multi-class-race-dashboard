using MulticlassRace.Data.Seed;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using multi_class_race_dashboard.Components.Pages;
using MulticlassRace.Data;
using MulticlassRace.Models;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Races;

namespace MulticlassRace.Tests.Pages;

public class RacesPageTests : PageTestContext
{
    private static readonly Guid WecSetting = new(SeedIds.DefaultClassSettingId);
    private static readonly Guid Hypercar = new(SeedIds.DefaultHypercarItemId);

    private Guid championshipId;
    private Guid seasonId;
    private Guid playerId;

    private async Task SeedSeasonAsync()
    {
        await using var context = Db.CreateContext();
        var championship = new MulticlassRace.Models.Championship { ChampionshipId = Guid.NewGuid(), ChampionshipName = "WEC 2026" };
        var season = new Season { SeasonId = Guid.NewGuid(), SeasonName = "Season 1", Championship = championship };

        // Without the player's driver and car, clicking a race asks for those first.
        season.PlayerDriver = new Driver
        {
            DriverId = Guid.NewGuid(), DriverName = "Me", CarDisplayName = "499P", Car = "ferrari_499p", Skin = "red",
            IsHuman = true, ChampionshipId = championship.ChampionshipId
        };
        context.Seasons.Add(season);
        await context.SaveChangesAsync();

        championshipId = championship.ChampionshipId;
        seasonId = season.SeasonId;
        playerId = season.PlayerDriver.DriverId;
    }

    private async Task JoinTeamAsync(Guid teamId)
    {
        await using var context = Db.CreateContext();
        (await context.Driver.SingleAsync(d => d.DriverId == playerId)).Team = await context.Teams.SingleAsync(t => t.TeamId == teamId);
        await context.SaveChangesAsync();
    }

    private async Task<Guid> SeedTeamAsync(string name)
    {
        await using var context = Db.CreateContext();
        var hypercar = await context.ClassSettingItems.SingleAsync(i => i.ClassSettingItemId == Hypercar);
        var team = new Team { TeamId = Guid.NewGuid(), TeamName = name, ChampionshipId = championshipId, ClassSettingItems = { hypercar } };
        context.Teams.Add(team);
        await context.SaveChangesAsync();
        return team.TeamId;
    }

    private async Task<(Guid TeamId, Guid[] DriverIds)> SeedTeamWithDriversAsync(string name, params string[] drivers)
    {
        await using var context = Db.CreateContext();
        var hypercar = await context.ClassSettingItems.SingleAsync(i => i.ClassSettingItemId == Hypercar);
        var team = new Team { TeamId = Guid.NewGuid(), TeamName = name, ChampionshipId = championshipId, ClassSettingItems = { hypercar } };

        foreach (var driver in drivers)
        {
            team.Drivers.Add(new Driver
            {
                DriverId = Guid.NewGuid(), DriverName = driver, CarDisplayName = "499P", Car = "ferrari_499p", Skin = "red"
            });
        }

        context.Teams.Add(team);
        await context.SaveChangesAsync();
        return (team.TeamId, team.Drivers.OrderBy(d => d.DriverName).Select(d => d.DriverId).ToArray());
    }

    private IRenderedComponent<Races> RenderSelected()
    {
        Services.GetRequiredService<FakeNavigationManager>()
            .NavigateTo($"/races?championshipId={championshipId}&seasonId={seasonId}");

        var cut = RenderComponent<Races>();
        cut.WaitForElement(".wec-toolbar");
        return cut;
    }

    [Fact]
    public void WithoutSelection_AsksForChampionshipAndSeason()
    {
        var cut = RenderComponent<Races>();

        Assert.Equal("Select a championship and a season to view races.", cut.WaitForElement("td.wec-empty").TextContent);
        Assert.Empty(cut.FindAll(".wec-toolbar"));
    }

    [Fact]
    public async Task ChoosingChampionshipThenSeason_LoadsRaces()
    {
        await SeedSeasonAsync();
        RaceService.AddRace(seasonId, "Spa 6h");
        var cut = RenderComponent<Races>();
        cut.WaitForElement("#filter-championship");

        Assert.Empty(cut.FindAll("#filter-season"));

        cut.Find("#filter-championship").Change(championshipId.ToString());
        cut.WaitForElement("#filter-season").Change(seasonId.ToString());

        cut.WaitForAssertion(() => Assert.Contains("Spa 6h", cut.Find("tbody").TextContent));
        Assert.Contains("WEC 2026", cut.Find(".wec-breadcrumb").TextContent);
    }

    [Fact]
    public async Task QueryString_PreselectsChampionshipAndSeason()
    {
        await SeedSeasonAsync();
        RaceService.AddRace(seasonId, "Le Mans");

        var cut = RenderSelected();

        cut.WaitForAssertion(() => Assert.Contains("Le Mans", cut.Find("tbody").TextContent));
        Assert.Equal(championshipId.ToString(), cut.Find("#filter-championship").GetAttribute("value"));
    }

    [Fact]
    public async Task SeasonWithoutRaces_ShowsCreateHint()
    {
        await SeedSeasonAsync();

        var cut = RenderSelected();

        Assert.Equal("No races found. Click Add Race to create one.", cut.Find("td.wec-empty").TextContent);
    }

    [Fact]
    public async Task Sorting_ByRaceTogglesOrder()
    {
        await SeedSeasonAsync();
        RaceService.AddRace(seasonId, "Alpha");
        RaceService.AddRace(seasonId, "Beta");
        var cut = RenderSelected();

        IEnumerable<string> Names() => cut.FindAll("tbody .wec-hero__name").Select(name => name.TextContent);
        Assert.Equal(new[] { "Alpha", "Beta" }, Names());

        cut.Find("th .wec-table__sort").Click();

        Assert.Equal(new[] { "Beta", "Alpha" }, Names());
    }

    [Fact]
    public async Task Row_ShowsTrackPhotoMapAndLength()
    {
        await SeedSeasonAsync();
        var race = RaceService.AddRace(seasonId, "Spa 6h");
        race.TrackName = "spa";
        race.TrackLayout = "gp";
        race.TimedRaceMinutes = 360;
        var cut = RenderSelected();

        Assert.Equal("/track-image?track=spa&type=preview&layout=gp", cut.Find(".wec-hero__photo").GetAttribute("src"));
        Assert.Equal("/track-image?track=spa&type=outline&layout=gp", cut.Find(".wec-race-map__img").GetAttribute("src"));
        Assert.Empty(cut.FindAll(".wec-hero__warn"));
        Assert.Equal("6h 00m", cut.Find(".wec-race-length__value").TextContent);
        Assert.Equal("Not started", cut.Find(".wec-race-info__status").TextContent.Trim(), ignoreCase: true);
        Assert.Equal(new[] { "WEC", "Standard" }, cut.FindAll(".wec-race-info__list dd").Select(dd => dd.TextContent));
    }

    [Fact]
    public async Task PresetRaces_KeepCalendarOrderAndAskForATrack()
    {
        await SeedSeasonAsync();
        var second = RaceService.AddRace(seasonId, "Alpha", null, WecSetting);
        (second.RoundNumber, second.Venue, second.PointSettingId) = (2, "Fuji Speedway", new Guid(SeedIds.DefaultPointSettingId));
        RaceService.AddRace(seasonId, "Zulu", null, WecSetting).RoundNumber = 1;
        var cut = RenderSelected();

        Assert.Equal(new[] { "Zulu", "Alpha" }, cut.FindAll("tbody .wec-hero__name").Select(n => n.TextContent));
        Assert.Contains("Fuji Speedway", cut.FindAll(".wec-hero__track").Single().TextContent);

        Assert.Equal(2, cut.FindAll(".wec-hero__warn").Count);

        cut.FindAll(".wec-choose-track")[1].Click();
        cut.WaitForElement("#race-name").Change("Renamed");
        Assert.Contains("Real circuit: Fuji Speedway", cut.Markup);
        cut.Find(".wec-modal__btn--primary").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));
        Assert.Equal("Renamed", Assert.Single(RaceService.Updated).RaceName);
    }

    [Fact]
    public async Task AddRace_ValidatesNameThenTrack()
    {
        await SeedSeasonAsync();
        var toasts = new List<string>();
        Toast.ToastChanged += message => toasts.Add(message.Message);
        var cut = RenderSelected();

        cut.Find(".wec-toolbar .wec-toolbar__btn:nth-child(2)").Click();
        cut.Find(".wec-modal__btn--primary").Click();
        cut.Find("#race-name").Change("Monza 6h");
        cut.Find(".wec-modal__btn--primary").Click();

        Assert.Equal(new[] { "Race name is required.", "Select a track." }, toasts);
    }

    [Fact]
    public async Task AddRace_DefaultsToDefaultPointAndClassSettings()
    {
        await SeedSeasonAsync();
        var cut = RenderSelected();

        cut.Find(".wec-toolbar .wec-toolbar__btn:nth-child(2)").Click();

        Assert.Contains("Standard (default)", cut.Find("#race-point-setting").TextContent);
        Assert.Equal("WEC (default)", cut.Find("#race-class-setting option[selected], #race-class-setting option:nth-child(2)").TextContent);
        Assert.Contains("1:25", cut.Find("#race-point-setting").Closest(".wec-form-field")!.TextContent);
    }

    [Fact]
    public async Task AddRace_PickingTrackWithLayoutsRequiresLayout()
    {
        await SeedSeasonAsync();
        var toasts = new List<string>();
        Toast.ToastChanged += message => toasts.Add(message.Message);
        var cut = RenderSelected();
        cut.Find(".wec-toolbar .wec-toolbar__btn:nth-child(2)").Click();

        cut.Find("#race-name").Change("Spa");
        cut.Find("#race-track").Change("spa");

        cut.WaitForAssertion(() => Assert.True(cut.Find("#race-track-layout").HasAttribute("required")));
        Assert.Contains(cut.FindAll("#race-track-layout option"), o => o.TextContent == "Select layout...");

        cut.Find(".wec-modal__btn--primary").Click();
        Assert.Equal("Select a track layout.", toasts.Last());

        cut.Find("#race-track-layout").Change("gp");
        cut.Find(".wec-modal__btn--primary").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));
        var created = Assert.Single(RaceService.Created);
        Assert.Equal("spa", created.TrackName);
        Assert.Equal("gp", created.TrackLayout);
        Assert.Equal(900, created.RaceDuration);
        Assert.Equal(20, created.PracticeSessionMinutes);
    }

    [Fact]
    public async Task AddRace_ShowsEstimatedTimeFromBestLap()
    {
        await SeedSeasonAsync();
        var cut = RenderSelected();
        cut.Find(".wec-toolbar .wec-toolbar__btn:nth-child(2)").Click();

        Assert.Contains("No lap data recorded", cut.Find("#race-laps").ParentElement!.TextContent);

        cut.Find("#race-track").Change("monza");

        cut.WaitForAssertion(() => Assert.Contains("Estimated race time: 15m 00s", cut.Find("#race-laps").ParentElement!.TextContent));
    }

    [Fact]
    public async Task EditRace_PrefillsFormAndSaves()
    {
        await SeedSeasonAsync();
        RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = RenderSelected();

        cut.Find("button[title='Edit Monza']").Click();
        cut.WaitForElement("#race-name");

        Assert.Equal("Edit Race", cut.Find(".wec-modal__header span").TextContent);
        Assert.Equal("Monza", cut.Find("#race-name").GetAttribute("value"));
    }

    [Fact]
    public async Task DeleteRace_ConfirmsAndRemovesRow()
    {
        await SeedSeasonAsync();
        var race = RaceService.AddRace(seasonId, "Doomed");
        var cut = RenderSelected();

        cut.Find("button[title='Delete Doomed']").Click();
        Assert.Contains("Delete Doomed?", cut.Find(".wec-modal__body").TextContent);
        cut.Find(".wec-modal__btn--danger").Click();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("td.wec-empty")));
        Assert.Equal(new[] { race.RaceId }, RaceService.Deleted);
    }

    [Fact]
    public async Task ClickingRaceRow_OpensSessionsOnTeamsTabWhenNoTeamsEntered()
    {
        await SeedSeasonAsync();
        await SeedTeamAsync("Ferrari");
        RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = RenderSelected();

        cut.Find("tbody tr").Click();

        cut.WaitForAssertion(() => Assert.Contains("Sessions — Monza", cut.Find(".wec-modal__header span").TextContent));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".wec-race-teams")));
        Assert.Contains("wec-tab--active", cut.FindAll(".wec-modal .wec-tab")[0].ClassList);
        Assert.All(cut.FindAll(".wec-modal .wec-tab").Skip(1), tab => Assert.True(tab.HasAttribute("disabled")));
        Assert.Contains("Ferrari", cut.Find(".wec-race-teams__list").TextContent);
        Assert.Equal("Hypercar", cut.Find(".wec-race-teams__row .wec-badge").TextContent);
    }

    [Fact]
    public async Task EnteringTeam_SavesItAndUnlocksPracticeAndQualifying()
    {
        await SeedSeasonAsync();
        var teamId = await SeedTeamAsync("Ferrari");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();
        cut.WaitForElement(".wec-race-teams__row input").Change(true);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(new[] { teamId }, RaceService.TeamsByRace[race.RaceId]);
            Assert.False(cut.FindAll(".wec-modal .wec-tab")[1].HasAttribute("disabled"));
            Assert.False(cut.FindAll(".wec-modal .wec-tab")[2].HasAttribute("disabled"));
        });
        Assert.True(cut.FindAll(".wec-modal .wec-tab")[3].HasAttribute("disabled"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlayerWithoutClass_IsWarnedCannotStartAndCanOpenTheFix(bool hasTeam)
    {
        await SeedSeasonAsync();
        var enteredId = await SeedTeamAsync("Ferrari");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = new HashSet<Guid> { enteredId };

        if (hasTeam)
        {
            await using var context = Db.CreateContext();
            var team = new Team { TeamId = Guid.NewGuid(), TeamName = "My Team", ChampionshipId = championshipId };
            context.Teams.Add(team);
            await context.SaveChangesAsync();
            await JoinTeamAsync(team.TeamId);
        }

        var cut = RenderSelected();
        cut.Find("tbody tr").Click();

        var warning = cut.WaitForElement(".wec-player-problem");
        Assert.Contains(hasTeam ? "My Team" : "without a team", warning.TextContent);
        Assert.True(cut.Find(".bi-play-fill").ParentElement!.HasAttribute("disabled"));

        cut.Find(".wec-player-problem__fix").Click();

        // The driver setup takes the place of the race window.
        Assert.Equal("Me", cut.WaitForElement("#player-name").GetAttribute("value"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlayerNotEntered_CannotStartUntilEnteredFromTheWarning(bool teamEntered)
    {
        await SeedSeasonAsync();
        var rivalId = await SeedTeamAsync("Ferrari");
        var (mineId, _) = await SeedTeamWithDriversAsync("My Team", "Mate");
        await JoinTeamAsync(mineId);
        var me = playerId;
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = teamEntered ? new HashSet<Guid> { rivalId, mineId } : new HashSet<Guid> { rivalId };
        RaceService.ExcludedDriversByRace[race.RaceId] = teamEntered ? new HashSet<Guid> { me } : new HashSet<Guid>();
        // Practice results lock the Teams tab, so the warning is the only way in.
        RaceService.SessionsByRace[race.RaceId] = new List<SessionModel>
        {
            new() { SessionType = SessionType.Practice, DriverStandings = { new DriverStandingModel { DriverName = "Bob", TeamName = "Ferrari", TeamClassName = "Hypercar" } } }
        };
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();

        Assert.Contains("Me is not entered", cut.WaitForElement(".wec-player-problem").TextContent);
        Assert.True(cut.Find(".bi-play-fill").ParentElement!.HasAttribute("disabled"));

        cut.Find(".wec-player-problem__fix").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-player-problem")));
        Assert.False(cut.Find(".bi-play-fill").ParentElement!.HasAttribute("disabled"));
        Assert.Contains(mineId, RaceService.TeamsByRace[race.RaceId]);
        Assert.Empty(RaceService.ExcludedDriversByRace[race.RaceId]);
    }

    [Fact]
    public async Task PlayerWithAClass_IsNotWarned()
    {
        await SeedSeasonAsync();
        var enteredId = await SeedTeamAsync("Ferrari");
        await JoinTeamAsync(enteredId);
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = new HashSet<Guid> { enteredId };
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();

        cut.WaitForElement(".bi-play-fill");
        Assert.Empty(cut.FindAll(".wec-player-problem"));
        Assert.False(cut.Find(".bi-play-fill").ParentElement!.HasAttribute("disabled"));
    }

    [Fact]
    public async Task WithoutADriver_ClickingARace_AsksForDriverAndCarFirst()
    {
        await SeedSeasonAsync();
        await using (var context = Db.CreateContext())
        {
            (await context.Seasons.SingleAsync()).PlayerDriverId = null;
            await context.SaveChangesAsync();
        }

        RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = RenderSelected();

        cut.Find("tbody tr").Click();

        cut.WaitForElement("#player-name");
        Assert.Empty(cut.FindAll(".wec-race-teams"));
    }

    private IRenderedComponent<Races> OpenTeamsTab()
    {
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();
        cut.WaitForElement(".wec-race-teams__row");
        return cut;
    }

    [Fact]
    public async Task TeamRows_ShowTheDriverButtonWithListsClosed()
    {
        await SeedSeasonAsync();
        var (teamId, _) = await SeedTeamWithDriversAsync("Ferrari", "Alice", "Bob", "Cara");
        RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = OpenTeamsTab();

        var toggle = cut.Find(".wec-race-teams__row button");
        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
        Assert.Equal("Show Ferrari drivers", toggle.GetAttribute("title"));
        Assert.Equal($"race-team-drivers-{teamId:N}", toggle.GetAttribute("aria-controls"));
        Assert.Equal("0 / 3 drivers", cut.Find(".wec-race-teams__count").TextContent);
        Assert.Empty(cut.FindAll(".wec-race-teams__drivers"));

        // Ticking the team enters every driver but leaves the list closed.
        cut.Find(".wec-race-teams__row input").Change(true);

        cut.WaitForAssertion(() => Assert.Equal("3 / 3 drivers", cut.Find(".wec-race-teams__count").TextContent));
        Assert.Empty(cut.FindAll(".wec-race-teams__drivers"));
    }

    [Fact]
    public async Task OpeningTheList_ShowsEachDriverWithCarAndSkin()
    {
        await SeedSeasonAsync();
        await SeedTeamWithDriversAsync("Ferrari", "Alice", "Bob", "Cara");
        RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = OpenTeamsTab();

        cut.Find(".wec-race-teams__row button").Click();

        Assert.Equal("true", cut.Find(".wec-race-teams__row button").GetAttribute("aria-expanded"));
        Assert.Equal("Hide Ferrari drivers", cut.Find(".wec-race-teams__row button").GetAttribute("title"));
        Assert.Equal(new[] { "Alice", "Bob", "Cara" },
            cut.FindAll(".wec-race-teams__driver-name").Select(l => l.TextContent));
        Assert.All(cut.FindAll(".wec-race-teams__driver-car"), c => Assert.Equal("499P · red", c.TextContent));
        Assert.Equal(3, cut.FindAll(".wec-race-teams__driver .wec-drivers__car-img").Count);
        Assert.All(cut.FindAll(".wec-race-teams__drivers input"), input => Assert.False(input.HasAttribute("checked")));

        cut.Find(".wec-race-teams__row button").Click();
        Assert.Empty(cut.FindAll(".wec-race-teams__drivers"));
    }

    [Fact]
    public async Task TickingDriverOfUnselectedTeam_EntersTeamWithOnlyThatDriver()
    {
        await SeedSeasonAsync();
        var (teamId, drivers) = await SeedTeamWithDriversAsync("Ferrari", "Alice", "Bob", "Cara");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = OpenTeamsTab();
        cut.Find(".wec-race-teams__row button").Click();

        cut.Find($"#race-driver-{drivers[1]:N}").Change(true);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(new[] { teamId }, RaceService.TeamsByRace[race.RaceId]);
            Assert.Equal(new HashSet<Guid> { drivers[0], drivers[2] }, RaceService.ExcludedDriversByRace[race.RaceId]);
            Assert.Equal("1 / 3 drivers", cut.Find(".wec-race-teams__count").TextContent);
        });
        Assert.True(cut.Find($"#race-driver-{drivers[1]:N}").HasAttribute("checked"));
        Assert.NotEmpty(cut.FindAll(".wec-race-teams__row--selected"));
    }

    [Fact]
    public async Task UntickingDriver_SavesOnlyThatDriverAsLeftOut()
    {
        await SeedSeasonAsync();
        var (teamId, drivers) = await SeedTeamWithDriversAsync("Ferrari", "Alice", "Bob", "Cara");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = OpenTeamsTab();
        cut.Find(".wec-race-teams__row input").Change(true);
        cut.WaitForAssertion(() => Assert.Equal("3 / 3 drivers", cut.Find(".wec-race-teams__count").TextContent));
        cut.Find(".wec-race-teams__row button").Click();

        cut.Find($"#race-driver-{drivers[1]:N}").Change(false);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(new[] { drivers[1] }, RaceService.ExcludedDriversByRace[race.RaceId]);
            Assert.Equal("2 / 3 drivers", cut.Find(".wec-race-teams__count").TextContent);
        });
        Assert.False(cut.Find($"#race-driver-{drivers[1]:N}").HasAttribute("checked"));
        Assert.Equal(new[] { teamId }, RaceService.TeamsByRace[race.RaceId]);
    }

    [Fact]
    public async Task UntickingEveryDriver_TakesTheTeamOutAndKeepsTheListOpen()
    {
        await SeedSeasonAsync();
        var (_, drivers) = await SeedTeamWithDriversAsync("Ferrari", "Alice", "Bob");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = OpenTeamsTab();
        cut.Find(".wec-race-teams__row input").Change(true);
        cut.WaitForAssertion(() => Assert.Equal("2 / 2 drivers", cut.Find(".wec-race-teams__count").TextContent));
        cut.Find(".wec-race-teams__row button").Click();

        cut.Find($"#race-driver-{drivers[0]:N}").Change(false);
        cut.WaitForAssertion(() => Assert.Equal("1 / 2 drivers", cut.Find(".wec-race-teams__count").TextContent));
        cut.Find($"#race-driver-{drivers[1]:N}").Change(false);

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(RaceService.TeamsByRace[race.RaceId]);
            Assert.Empty(RaceService.ExcludedDriversByRace[race.RaceId]);
            Assert.Empty(cut.FindAll(".wec-race-teams__row--selected"));
        });
        Assert.NotEmpty(cut.FindAll(".wec-race-teams__drivers"));
    }

    [Fact]
    public async Task SavedEntry_ShowsItsCountAndTicksTheSavedDrivers()
    {
        await SeedSeasonAsync();
        var (teamId, drivers) = await SeedTeamWithDriversAsync("Ferrari", "Alice", "Bob");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = new HashSet<Guid> { teamId };
        RaceService.ExcludedDriversByRace[race.RaceId] = new HashSet<Guid> { drivers[0] };
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();
        cut.WaitForElement(".wec-modal .wec-tab").Click();

        cut.WaitForAssertion(() => Assert.Equal("1 / 2 drivers", cut.Find(".wec-race-teams__count").TextContent));
        Assert.Empty(cut.FindAll(".wec-race-teams__drivers"));

        cut.Find(".wec-race-teams__row button").Click();

        Assert.False(cut.Find($"#race-driver-{drivers[0]:N}").HasAttribute("checked"));
        Assert.True(cut.Find($"#race-driver-{drivers[1]:N}").HasAttribute("checked"));
    }

    [Fact]
    public async Task SelectAllVisible_EntersEveryTeamAndTogglesLabel()
    {
        await SeedSeasonAsync();
        var a = await SeedTeamAsync("A");
        var b = await SeedTeamAsync("B");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();
        cut.WaitForElement(".wec-race-teams__select-all input").Change(true);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(new HashSet<Guid> { a, b }, RaceService.TeamsByRace[race.RaceId]);
            Assert.Equal("Unselect all visible", cut.Find(".wec-race-teams__select-all span").TextContent);
        });
    }

    [Fact]
    public async Task RaceWithEnteredTeams_OpensOnPracticeTabWithControls()
    {
        await SeedSeasonAsync();
        var teamId = await SeedTeamAsync("Ferrari");
        await JoinTeamAsync(teamId);
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = new HashSet<Guid> { teamId };
        var cut = RenderSelected();

        cut.Find("tbody tr").Click();

        cut.WaitForElement("#race-session-weather");
        Assert.Contains("wec-tab--active", cut.FindAll(".wec-modal .wec-tab")[1].ClassList);
        Assert.Equal(new[] { "Clear", "Heavy Clouds", "Heavy Fog", "Light Clouds", "Light Fog", "Mid Clear", "Mid Clouds" },
            cut.FindAll("#race-session-weather option").Select(o => o.TextContent));
        Assert.Equal("Start Session", cut.Find(".wec-btn-title button").TextContent.Trim());
        Assert.False(cut.Find(".wec-btn-title button").HasAttribute("disabled"));
    }

    [Fact]
    public async Task StartSession_LaunchesWithChosenConditions()
    {
        await SeedSeasonAsync();
        var teamId = await SeedTeamAsync("Ferrari");
        await JoinTeamAsync(teamId);
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = new HashSet<Guid> { teamId };
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();
        cut.WaitForElement("#race-session-weather").Change("1_heavy_fog");
        cut.Find("#race-session-time-of-day").Change("Sunset (18:00)");
        cut.Find(".wec-penalties-setting input").Change(false);

        cut.Find(".wec-btn-title button").Click();

        cut.WaitForAssertion(() => Assert.Single(RaceService.Launched));
        Assert.Equal((race.RaceId, SessionType.Practice, "1_heavy_fog", 80d, false), RaceService.Launched[0]);
    }

    [Fact]
    public async Task StartSession_AsksWhenCarsExceedPits_NoStaysAndYesStarts()
    {
        await SeedSeasonAsync();
        var first = await SeedTeamAsync("Ferrari");
        var second = await SeedTeamAsync("Porsche");
        await JoinTeamAsync(first);
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = new HashSet<Guid> { first, second };
        TrackService.PitCount = 1;
        RaceService.CarsDoNotFit = true;
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();
        cut.WaitForElement(".wec-btn-title");

        Assert.Contains("number of cars (2) is more than the number of pits (1)", cut.Find(".wec-btn-title").GetAttribute("title"));

        cut.Find(".wec-btn-title button").Click();
        cut.WaitForAssertion(() => Assert.Contains("only 1 pit boxes", cut.Find(".wec-sc-warning__message").TextContent));
        cut.Find(".wec-sc-warning__no").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-sc-warning__no")));
        Assert.Empty(RaceService.Launched);

        cut.Find(".wec-btn-title button").Click();
        cut.WaitForElement(".wec-sc-warning__yes").Click();
        cut.WaitForAssertion(() => Assert.Single(RaceService.Launched));
    }

    [Fact]
    public async Task SessionWithResults_ShowsStandingsTableAndFiltersByClass()
    {
        await SeedSeasonAsync();
        var teamId = await SeedTeamAsync("Ferrari");
        var race = RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        RaceService.TeamsByRace[race.RaceId] = new HashSet<Guid> { teamId };
        RaceService.SessionsByRace[race.RaceId] = new List<SessionModel>
        {
            new()
            {
                SessionType = SessionType.Qualifying,
                SessionDate = new DateTime(2026, 3, 4),
                DriverStandings =
                {
                    new DriverStandingModel { Position = 1, DriverName = "Alonso", TeamName = "Ferrari", TeamClassName = "Hypercar", BestLapTimeMs = 83456 },
                    new DriverStandingModel { Position = 2, DriverName = "Button", TeamName = "McLaren", TeamClassName = "GT3", BestLapTimeMs = 0 }
                }
            }
        };
        var cut = RenderSelected();

        cut.Find("tbody tr").Click();

        cut.WaitForAssertion(() => Assert.Equal("Race", cut.Find(".wec-modal .wec-tab.wec-tab--active").TextContent));
        Assert.Contains("No Race sessions for this race.", cut.Find(".wec-empty").TextContent);

        cut.FindAll(".wec-modal .wec-tab")[2].Click();

        cut.WaitForElement(".wec-session-block table");
        Assert.DoesNotContain("All classes", cut.Find("#standing-class-filter").InnerHtml);
        Assert.Equal(new[] { "Button" }, cut.FindAll(".wec-session-block tbody tr td:nth-child(2)").Select(td => td.TextContent));
        Assert.Contains("—", cut.Find(".wec-session-block tbody").TextContent);

        cut.Find("#standing-class-filter").Change("Hypercar");

        Assert.Equal(new[] { "Alonso" }, cut.FindAll(".wec-session-block tbody tr td:nth-child(2)").Select(td => td.TextContent));
        Assert.Contains("1:23.456", cut.Find(".wec-session-block tbody").TextContent);
    }

    [Fact]
    public async Task ClosingSessionsModal_RemovesItAndKeepsList()
    {
        await SeedSeasonAsync();
        RaceService.AddRace(seasonId, "Monza", "monza", WecSetting);
        var cut = RenderSelected();
        cut.Find("tbody tr").Click();
        cut.WaitForElement(".wec-modal__close").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".wec-modal")));
        Assert.Contains("Monza", cut.Find("tbody").TextContent);
    }
}
