using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MulticlassRace.Data.Seed;
using MulticlassRace.Models;
using MulticlassRace.Services.Championships;
using MulticlassRace.Services.Races;
using MulticlassRace.Services.Starter;
using MulticlassRace.Services.Teams;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

/// <summary>The player's driver and team per season, and the teams a championship keeps for itself.</summary>
public class SeasonPlayerTests : PageTestContext
{
    private static readonly Guid Hypercar = new(SeedIds.DefaultHypercarItemId);

    private readonly Guid championship = Guid.NewGuid();
    private readonly Guid season = Guid.NewGuid();

    private async Task SeedAsync(bool finished = false)
    {
        await using var context = Db.CreateContext();
        context.Seasons.Add(new Season
        {
            SeasonId = season, SeasonName = "2027", IsFinished = finished,
            Championship = new Championship { ChampionshipId = championship, ChampionshipName = "WEC" }
        });
        await context.SaveChangesAsync();
    }

    private async Task AddTeamAsync(string name, Guid? owner, params string[] drivers)
    {
        await using var context = Db.CreateContext();
        context.Teams.Add(new Team
        {
            TeamId = Guid.NewGuid(), TeamName = name, ChampionshipId = owner,
            ClassSettingItems = { await context.ClassSettingItems.SingleAsync(i => i.ClassSettingItemId == Hypercar) },
            Drivers = drivers.Select(d => new Driver { DriverId = Guid.NewGuid(), DriverName = d, Car = "", CarDisplayName = "", Skin = "", ChampionshipId = owner }).ToList()
        });
        await context.SaveChangesAsync();
    }

    private static SeasonPlayerForm Form(string team = "My Team", string name = "Me", SeasonDriverForm? second = null) => new()
    {
        DriverName = name, TeamName = team, Car = "ferrari_499p", CarDisplayName = "Ferrari 499P", Skin = "red", ClassItemId = Hypercar, SecondDriver = second
    };

    private static SeasonDriverForm Second(string name = "Mate") => new() { DriverName = name, Car = "ferrari_499p", CarDisplayName = "Ferrari 499P", Skin = "yellow" };

    private async Task SaveAsync(SeasonPlayerForm form)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISeasonPlayerService>().SaveAsync(season, form);
    }

    private async Task<DriverModel?> PlayerAsync()
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISeasonPlayerService>().GetAsync(season);
    }

    [Fact]
    public async Task ATypedTeamName_CreatesATeamForThisChampionshipOnly()
    {
        await SeedAsync();

        await SaveAsync(Form());

        var player = await PlayerAsync();
        Assert.Equal(("Me", "My Team", "Hypercar"), (player!.DriverName, player.TeamName, Assert.Single(player.ClassTags).ItemName));
        await using var context = Db.CreateContext();
        Assert.Equal(championship, (await context.Teams.SingleAsync()).ChampionshipId);
    }

    [Fact]
    public async Task ANewTeamName_RenamesTheTeam_AndAnExistingOneIsJoined()
    {
        await SeedAsync();
        await AddTeamAsync("Ferrari", championship, "Bob");
        await SaveAsync(Form());

        await SaveAsync(Form("Better Team"));
        await using (var context = Db.CreateContext())
        {
            Assert.Equal(["Better Team", "Ferrari"], await context.Teams.Select(t => t.TeamName).OrderBy(n => n).ToListAsync());
        }

        await SaveAsync(Form("ferrari"));
        Assert.Equal("Ferrari", (await PlayerAsync())!.TeamName);
    }

    [Fact]
    public async Task TheSecondDriver_IsAdded_RenamedAndRemoved()
    {
        await SeedAsync();
        await SaveAsync(Form(second: Second()));
        Assert.Equal("Mate", (await PlayerAsync())!.SecondDriverName);

        using (var scope = Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ISeasonPlayerService>();
            var form = await service.GetFormAsync(season);
            form.ClassItemId = Hypercar;
            form.SecondDriver!.DriverName = "New Mate";
            await service.SaveAsync(season, form);
        }

        Assert.Equal("New Mate", (await PlayerAsync())!.SecondDriverName);

        await SaveAsync(Form());

        Assert.Null((await PlayerAsync())!.SecondDriverName);
    }

    [Theory]
    [InlineData("", "My Team")]
    [InlineData("Me", " ")]
    [InlineData("bob", "My Team")]
    public async Task IncompleteOrTakenNames_AreRefused(string name, string team)
    {
        await SeedAsync();
        await AddTeamAsync("Ferrari", championship, "Bob");

        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveAsync(Form(team, name)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveAsync(Form(second: Second("ME"))));
    }

    [Fact]
    public async Task AFinishedSeason_KeepsItsDriver()
    {
        await SeedAsync(finished: true);

        await Assert.ThrowsAnyAsync<Exception>(() => SaveAsync(Form()));
        Assert.Null(await PlayerAsync());
    }

    [Fact]
    public async Task CopiedTeams_AreAddedOnce_AndLiveApartFromTheMainMenu()
    {
        await SeedAsync();
        await AddTeamAsync("Ferrari", null, "Bob");

        async Task<int> CopyAsync()
        {
            using var scope = Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IChampionshipTeamService>().CopyMissingAsync(championship);
        }

        Assert.Equal((1, 0), (await CopyAsync(), await CopyAsync()));

        await using (var context = Db.CreateContext())
        {
            (await context.Teams.SingleAsync(t => t.ChampionshipId == null)).TeamName = "Renamed";
            await context.SaveChangesAsync();
        }

        await using var check = Db.CreateContext();
        var copy = await check.Teams.Include(t => t.Drivers).Include(t => t.ClassSettingItems).SingleAsync(t => t.ChampionshipId == championship);
        Assert.Equal(("Ferrari", "Bob", "Hypercar"), (copy.TeamName, Assert.Single(copy.Drivers).DriverName, Assert.Single(copy.ClassSettingItems).Name));
    }

    [Fact]
    public async Task ACarChosenLaterInTheMainMenu_ReachesTheChampionship()
    {
        await SeedAsync();
        await AddTeamAsync("Ferrari", null, "Bob");
        using var scope = Services.CreateScope();
        var teams = scope.ServiceProvider.GetRequiredService<IChampionshipTeamService>();
        await teams.CopyMissingAsync(championship);

        await using (var context = Db.CreateContext())
        {
            (await context.Driver.SingleAsync(d => d.ChampionshipId == null)).Car = "ferrari_499p";
            await context.SaveChangesAsync();
        }

        await teams.FillMissingCarsAsync(championship);

        await using var check = Db.CreateContext();
        Assert.All(await check.Driver.ToListAsync(), d => Assert.Equal("ferrari_499p", d.Car));
    }

    // ---------- The real teams on a first start ----------

    [Fact]
    public async Task TheRealTeams_ComeWithClassesInWecAndImsa_ButWithoutCars()
    {
        // The app adds IMSA with a migration; this database is made from the model, so it starts with WEC only.
        await using (var seed = Db.CreateContext())
        {
            seed.ClassSettings.Add(new ClassSetting
            {
                ClassSettingName = "IMSA",
                Items =
                {
                    new ClassSettingItem { Name = "GTP", Order = 1, Color = "#e10600" },
                    new ClassSettingItem { Name = "LMP2", Order = 2, Color = "#0057b8" },
                    new ClassSettingItem { Name = "GTD", Order = 3, Color = "#00a651" },
                },
            });
            await seed.SaveChangesAsync();
        }

        using var scope = Services.CreateScope();
        var starter = scope.ServiceProvider.GetRequiredService<IStarterPresetService>();
        Assert.True(await starter.ShouldAskAsync());

        var (teams, drivers) = await starter.CreateAsync();

        Assert.False(await starter.ShouldAskAsync());
        Assert.Equal((0, 0), await starter.CreateAsync());
        await using var context = Db.CreateContext();
        var saved = await context.Teams.Include(t => t.Drivers).Include(t => t.ClassSettingItems).AsSplitQuery().ToListAsync();
        Assert.Equal((teams, drivers), (saved.Count, await context.Driver.CountAsync()));
        Assert.All(saved, t =>
        {
            Assert.NotEmpty(t.Drivers);
            Assert.Equal(2, t.ClassSettingItems.Select(i => i.ClassSettingId).Distinct().Count());
        });
        Assert.All(await context.Driver.ToListAsync(), d => Assert.Equal(string.Empty, d.Car));
    }

    [Fact]
    public async Task ChoosingToAddTeamsByHand_IsNotAskedAgain()
    {
        var starter = Services.GetRequiredService<IStarterPresetService>();

        await starter.ChooseManualAsync();

        Assert.False(await starter.ShouldAskAsync());
    }

    // ---------- The screen that covers the app while the game runs ----------

    [Fact]
    public void ALaunchedSession_IsPlayingUntilTheGameCloses()
    {
        var tracker = new SessionLaunchTracker();
        tracker.ObserveGame(true);
        Assert.Null(tracker.Playing);

        tracker.Record(new SessionLaunch(Guid.NewGuid(), SessionType.Race, "Monza", "", "", "monza", DateTimeOffset.UtcNow));
        tracker.ObserveGame(false);
        Assert.NotNull(tracker.Playing);

        tracker.ObserveGame(true);
        tracker.ObserveGame(false);
        Assert.Null(tracker.Playing);
        Assert.NotNull(tracker.Current);
    }

    [Fact]
    public void AGameThatNeverStarts_FreesTheApp()
    {
        var tracker = new SessionLaunchTracker();
        tracker.Record(new SessionLaunch(Guid.NewGuid(), SessionType.Race, "Monza", "", "", "monza", DateTimeOffset.UtcNow.AddMinutes(-1)));

        tracker.ObserveGame(false);

        Assert.Null(tracker.Playing);
    }
}
