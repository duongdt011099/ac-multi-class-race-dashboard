using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MulticlassRace.Data;
using MulticlassRace.Models;
using MulticlassRace.Repositories;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.Championships;
using MulticlassRace.Services.QuickRace;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

/// <summary>Trophies, prize money at the end of a season, and the drivers who stay for the next one.</summary>
public sealed class CareerRewardTests : IDisposable
{
    private readonly SqliteConnection connection = new("DataSource=:memory:");

    public CareerRewardTests() => connection.Open();

    public void Dispose() => connection.Dispose();

    /// <summary>Built by the migrations, not from the model: they are what is tested here.</summary>
    private AppDbContext Migrated()
    {
        var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        return context;
    }

    private static CareerService Service(AppDbContext context, SeasonCompletionNotifier? completions = null) => new(
        new CareerRepository(context), new QuickRaceRepository(context), new FakeContentService(), new FakeTrackService(),
        new CareerChangeNotifier(), completions ?? new SeasonCompletionNotifier());

    private static CareerState TeamOfFive()
    {
        var state = CareerEngine.Create(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" }, new Random(1));
        CareerEngine.SignCrew(state, CareerEngine.SuggestCrew(state).Select(d => d.Name).ToList());
        return state;
    }

    /// <summary>Runs the next race with the player in the given place of the class.</summary>
    private static void Finish(CareerState state, int place, bool simulated = false)
    {
        var ev = state.NextEvent!;
        var rows = CareerEngine.Simulate(state, ev, CareerEngine.BuildGrid(state, ev, 60), new Random(1));
        var order = rows.Where(r => r.Class == state.Class && !r.IsPlayer).ToList();
        order.Insert(place - 1, rows.Single(r => r.IsPlayer));

        for (var i = 0; i < order.Count; i++)
        {
            (order[i].ClassPosition, order[i].Laps) = (i + 1, 50);
        }

        state.Garage[0].Wear.Clear();
        CareerEngine.FinishEvent(state, ev, rows, simulated, new Random(1));
    }

    private static void FinishSeason(CareerState state, int place)
    {
        while (!state.SeasonOver)
        {
            Finish(state, place);
        }
    }

    // ---------- Trophies ----------

    [Theory]
    [InlineData(1, false, AchievementType.RaceWin)]
    [InlineData(2, false, AchievementType.RaceSecond)]
    [InlineData(3, false, AchievementType.RaceThird)]
    [InlineData(4, false, null)]
    [InlineData(1, true, null)]
    public async Task ADrivenPodium_EarnsACup_ASimulatedOneDoesNot(int place, bool simulated, AchievementType? expected)
    {
        using var context = Migrated();
        var service = Service(context);
        var career = await service.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" });

        await service.UpdateAsync(career.Id, s => Finish(s, place, simulated));

        var trophies = await context.Achievements.AsNoTracking().ToListAsync();
        Assert.Equal(expected, trophies.SingleOrDefault()?.Type);
        Assert.All(trophies, t => Assert.Equal((career.Id, null, "Test Team"), (t.CareerId!.Value, t.SeasonId, t.ChampionshipName)));
    }

    [Fact]
    public async Task Migration_GivesAnExistingCareer_TheSameTrophiesAsPlayingIt()
    {
        using var context = Migrated();
        var notifier = new SeasonCompletionNotifier();
        var completed = new List<SeasonCompletion>();
        notifier.Completed += completed.Add;
        var service = Service(context, notifier);
        var career = await service.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" });

        for (var race = 0; !(await service.GetAsync(career.Id))!.SeasonOver; race++)
        {
            var (place, simulated) = (race % 4 + 1, race % 5 == 4);
            await service.UpdateAsync(career.Id, s => Finish(s, place, simulated));
        }

        var played = await Trophies(context);
        Assert.Equal((await service.GetAsync(career.Id))!.History.Count, completed.Count);
        Assert.Contains(played, t => t.Contains("||"));

        // A damaged career next to it must not stop the app from starting.
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO Careers SELECT 'AAAAAAAA-0000-4000-A000-000000000001', '{{broken', UpdatedAt FROM Careers LIMIT 1".Replace("UpdatedAt", await ThirdColumn()));

        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("20270101100000_AddImsaClasses");
        await migrator.MigrateAsync();

        Assert.Equal(played, await Trophies(context));

        await service.DeleteAsync(career.Id);
        Assert.Empty(await Trophies(context));
    }

    private async Task<string> ThirdColumn()
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('Careers') WHERE cid = 2";
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<List<string>> Trophies(AppDbContext context)
        => (await context.Achievements.AsNoTracking().ToListAsync())
            .Select(a => $"{a.Type}|{a.DriverName}|{a.CareerId}|{a.ChampionshipName}|{a.SeasonName}|{a.RaceName}|{a.TrackName}|{a.ClassName}|{a.Points}|{a.Position}|{a.EarnedAt:s}")
            .Order(StringComparer.Ordinal).ToList();

    // ---------- Weekends of saved careers ----------

    [Fact]
    public async Task Migration_GivesSavedEventsTheirPracticeAndQualifyingDays()
    {
        using var context = Migrated();
        var service = Service(context);
        var career = await service.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" });
        var expected = Days((await service.GetAsync(career.Id))!);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync("20270102100000_AddCareerTrophies");
        context.ChangeTracker.Clear();
        var older = (await context.Careers.AsNoTracking().SingleAsync()).StateJson;
        Assert.DoesNotContain("QualifyingDate", older);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();
        Assert.Equal(expected, Days((await service.GetAsync(career.Id))!));
    }

    private static List<(string, DateOnly?, DateOnly, DateOnly)> Days(CareerState state)
        => state.Events.Select(e => (e.Name, e.PracticeDate, e.QualifyingDate, e.Date)).ToList();

    // ---------- Prize money ----------

    [Theory]
    [InlineData(CareerClass.Gt3)]
    [InlineData(CareerClass.Lmp2)]
    [InlineData(CareerClass.Hypercar)]
    public void TeamPrize_GrowsWithThePlace_AndOnlyPaysRacesThatWereRaced(CareerClass cls)
    {
        var prizes = Enumerable.Range(1, 10).Select(p => CareerRules.TeamPrize(cls, p, 10, 1)).ToList();

        Assert.Equal(prizes.OrderDescending(), prizes);
        Assert.True(prizes[^1] > 0 && prizes[0] > prizes[^1]);
        Assert.Equal(CareerRules.Round(prizes[0] / 2.0), CareerRules.TeamPrize(cls, 1, 10, 0.5));
        Assert.Equal(0, CareerRules.TeamPrize(cls, 1, 10, 0));
    }

    [Fact]
    public void TheSeasonsPrizes_ArePaidOnce_AlsoToASeasonThatEndedBeforeTheyExisted()
    {
        var state = TeamOfFive();
        FinishSeason(state, 2);
        var paid = state.Ledger.Where(l => l.Kind == LedgerKind.TeamPrize).Sum(l => l.Amount);
        var money = state.Money;

        Assert.True(paid > 0);
        Assert.Equal(paid, state.History.Sum(h => h.TeamPrize));
        CareerEngine.PayTeamPrizes(state);
        Assert.Equal(money, state.Money);

        // As it was saved by a version without prizes.
        state.Money -= paid;
        state.Ledger.RemoveAll(l => l.Kind == LedgerKind.TeamPrize);
        state.History.ForEach(h => (h.TeamPosition, h.TeamCount, h.TeamPrize) = (null, 0, 0));

        CareerEngine.PayTeamPrizes(state);
        Assert.Equal((money, paid), (state.Money, state.History.Sum(h => h.TeamPrize)));
    }

    // ---------- Extending contracts ----------

    [Fact]
    public void ExtendAll_TakesTheBestDriversFirst_AsFarAsTheMoneyGoes()
    {
        var state = TeamOfFive();
        FinishSeason(state, 1);
        var all = CareerEngine.Renewable(state);
        Assert.NotEmpty(all);
        Assert.Equal(all.OrderByDescending(t => CareerEngine.RatingOf(state, t.Name)).Select(t => t.Name), all.Select(t => t.Name));

        state.Money = CareerEngine.RenewalFee(state, all[0]);
        Assert.Equal(all[0].Name, Assert.Single(CareerEngine.Renewable(state)).Name);

        CareerEngine.Extend(state, all[0].Name);
        Assert.Equal(0, state.Money);
        Assert.Empty(CareerEngine.Renewable(state));
    }
}
