using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MulticlassRace.Models;
using MulticlassRace.Repositories;
using MulticlassRace.Repositories.Abstractions;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.QuickRace;
using MulticlassRace.Tests.Infrastructure;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

public class CareerTests
{
    private static CareerState NewCareer(int seed = 1) => CareerEngine.Create(
        new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" }, new Random(seed));

    [Theory]
    [InlineData("Test Player", null, null)]
    [InlineData("Racing 92", "career.err.driverNameLetters", null)]
    [InlineData("Đỗ Dương", "career.err.driverNameLetters", "career.err.teamNameLetters")]
    [InlineData("O'Neil-Smith", "career.err.driverNameLetters", "career.err.teamNameLetters")]
    [InlineData("  ", "career.err.driverName", "career.err.teamName")]
    public void Names_TakePlainLettersAndOnlyTheTeamTakesDigits(string name, string? driver, string? team)
    {
        Assert.Equal(driver, CareerEngine.DriverNameProblem(name));
        Assert.Equal(team, CareerEngine.TeamNameProblem(name));
    }

    private static void SimulateNext(CareerState state, Random random)
    {
        while (!state.IsRaceWeek)
        {
            CareerEngine.Advance(state, 7);
        }

        foreach (var car in state.Garage)
        {
            foreach (var part in car.BrokenParts.ToList())
            {
                car.Wear[part] = 0;
            }
        }

        var ev = state.NextEvent!;
        CareerEngine.FinishEvent(state, ev, CareerEngine.Simulate(state, ev, CareerEngine.BuildGrid(state, ev, 24), random), true, random);
    }

    private static List<CareerResultRow> PlayerFinishes(CareerState state, CareerEvent ev, int position)
    {
        var rows = CareerEngine.BuildGrid(state, ev, 24)
            .Where(c => c.Class == state.Class)
            .OrderBy(c => c.IsPlayer)
            .Select(c => new CareerResultRow { Driver = c.Driver, Team = c.Team, Class = c.Class, Laps = 20, IsPlayer = c.IsPlayer, IsTeam = c.IsTeam })
            .ToList();
        var player = rows[^1];
        rows.RemoveAt(rows.Count - 1);
        rows.Insert(position - 1, player);

        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].Position = rows[i].ClassPosition = i + 1;
        }

        return rows;
    }

    // ---------- Catalog ----------

    [Fact]
    public void Catalog_EveryEntryUsesKnownDriversAndModels_AndEveryDriverHasACountry()
    {
        Assert.All(CareerCatalog.Drivers, d => Assert.NotNull(d.Nationality));

        foreach (var entry in CareerCatalog.Series.SelectMany(s => s.Entries))
        {
            Assert.Equal(entry.Class, CareerCatalog.FindModel(entry.Model)!.Class);
            Assert.All(entry.Drivers, d => Assert.True(CareerCatalog.FindDriver(d) is not null, d));
        }

        Assert.All(CareerCatalog.Series.SelectMany(s => s.Rounds), r => Assert.Contains(r.Circuit, CareerCatalog.Circuits.Keys));
    }

    // ---------- Seasons ----------

    [Fact]
    public void Gt3Season_HasEveryWecAndImsaRound_InDateOrder()
    {
        var state = NewCareer();

        Assert.Equal(9, state.Events.Count(e => e.Series == CareerCatalog.Wec));
        Assert.Equal(11, state.Events.Count(e => e.Series == CareerCatalog.Imsa));
        Assert.Equal(state.Events.OrderBy(e => e.Date).Select(e => e.Id), state.Events.Select(e => e.Id));
    }

    [Theory]
    [InlineData("elms")]
    [InlineData("alms")]
    public void Lmp2Season_PairsImsaWithTheChosenLeMansSeries_AndRunsLeMans(string series)
    {
        var state = NewCareer();
        state.SeasonOver = true;
        state.EarnedClasses.Add(CareerClass.Lmp2);
        state.Rating = 75;
        state.Money = 5_000_000;

        CareerEngine.StartNextSeason(state, promote: true, series, new Random(1));

        Assert.Equal(CareerClass.Lmp2, state.Class);
        Assert.Equal(6, state.Events.Count(e => e.Series == series));
        Assert.Equal(7, state.Events.Count(e => e.Series == CareerCatalog.Imsa));
        Assert.Single(state.Events, e => e.Series == CareerCatalog.LeMans);
        Assert.DoesNotContain(state.Events, e => e.Series == CareerCatalog.Wec);
        Assert.Equal(2_000_000, state.Money);
    }

    [Theory]
    [InlineData(false, 75, 5_000_000)]
    [InlineData(true, 69, 5_000_000)]
    [InlineData(true, 75, 2_999_999)]
    public void Promotion_NeedsResultRatingAndMoney(bool earned, double rating, long money)
    {
        var state = NewCareer();
        state.SeasonOver = true;
        state.Rating = rating;
        state.Money = money;

        if (earned)
        {
            state.EarnedClasses.Add(CareerClass.Lmp2);
        }

        Assert.Throws<InvalidOperationException>(() => CareerEngine.StartNextSeason(state, true, "elms", new Random(1)));
        Assert.Equal(CareerClass.Gt3, state.Class);
        Assert.Equal(money, state.Money);
    }

    [Fact]
    public void WinningEveryRace_EarnsTheNextClass()
    {
        var state = NewCareer();
        var random = new Random(3);

        while (state.NextEvent is { } ev)
        {
            state.Garage[0] = new CareerCar();
            CareerEngine.FinishEvent(state, ev, PlayerFinishes(state, ev, 1), simulated: false, random);
        }

        Assert.True(state.SeasonOver);
        Assert.Contains(CareerClass.Lmp2, state.EarnedClasses);
        Assert.All(state.History, h => Assert.Equal(1, h.Position));
        Assert.True(CareerEngine.Promotion(state)!.RatingReached);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WholeSimulatedSeason_WithSponsorsAndRepairs_StaysSolvent(int seed)
    {
        var state = NewCareer(seed);
        var random = new Random(seed);
        CareerEngine.SignCrew(state, CareerEngine.SuggestCrew(state).Select(d => d.Name).ToList());

        while (!state.SeasonOver)
        {
            while (!state.IsRaceWeek)
            {
                CareerEngine.Advance(state, 7);
            }

            for (var i = 0; i < state.Garage.Count; i++)
            {
                foreach (var part in state.Garage[i].Wear.Where(w => w.Value > 65).Select(w => w.Key).ToList())
                {
                    if (state.Money >= CareerRules.PartPrice(state.Class, part) && CareerEngine.OrderOf(state, part) is null)
                    {
                        CareerEngine.OrderPart(state, part, PartSource.Supplier);
                    }
                }
            }

            var ev = state.NextEvent!;
            CareerEngine.FinishEvent(state, ev, CareerEngine.Simulate(state, ev, CareerEngine.BuildGrid(state, ev, 24), random), true, random);
            Assert.True(state.Money >= 0, $"{ev.Name}: {state.Money}");
        }

        // One simulated season does not pay for the LMP2 entry.
        Assert.InRange(state.Money, 0, CareerRules.PromotionFee(CareerClass.Lmp2) - 1);
        Assert.Equal(CareerRules.StartingRating, state.Rating);
    }

    [Fact]
    public void EveryContract_EndsWithTheSeason()
    {
        var state = NewCareer();
        state.Garage.Add(new CareerCar());
        CareerEngine.Hire(state, "Parker Thompson", 1);
        CareerEngine.Hire(state, "Ben Tuck", 2);
        state.SeasonOver = true;

        CareerEngine.StartNextSeason(state, false, "elms", new Random(1));

        Assert.Empty(state.Teammates);
        Assert.Empty(state.Sponsors);
        Assert.Equal(new DateOnly(2028, 1, 1), state.Today);
    }

    // ---------- Calendar and money ----------

    [Fact]
    public void AdvanceWeek_PaysSponsorsEveryMonday_AndStopsAtTheFirstSession()
    {
        var state = NewCareer();
        var weekly = state.Sponsors[0].Weekly;

        while (!state.IsRaceWeek)
        {
            CareerEngine.Advance(state, 7);
        }

        var next = state.NextSession!;
        Assert.Equal((SessionType.Practice, next.Date), (next.Type, state.Today));

        var mondays = Enumerable.Range(1, next.Date.DayOfYear - 1).Count(d => new DateOnly(2027, 1, 1).AddDays(d).DayOfWeek == DayOfWeek.Monday);
        Assert.Equal(mondays, state.Ledger.Count(l => l.Kind == LedgerKind.SponsorWeekly && l.Amount == weekly));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.Advance(state, 7));
    }

    [Fact]
    public void SigningASponsor_TakesTheSlot()
    {
        var state = NewCareer();
        state.Rating = Gold;
        var offer = state.Offers.First(o => o.Slot == SponsorSlot.Technical);
        var before = state.Money;

        CareerEngine.SignSponsor(state, offer.Id);

        Assert.DoesNotContain(state.Offers, o => o.Slot == SponsorSlot.Technical);
        Assert.Equal(before + offer.SigningBonus, state.Money);
    }

    private const double Gold = 90;

    [Theory]
    [InlineData(60, 1)]
    [InlineData(75, 2)]
    [InlineData(Gold, 4)]
    public void TheDriverLevel_OpensTheSponsorPlaces(double rating, int places)
    {
        var state = NewCareer();
        state.Rating = rating;

        while (CareerEngine.FreePlaces(state).Select(p => (SponsorSlot?)p).FirstOrDefault() is { } place)
        {
            CareerEngine.SignSponsor(state, state.Offers.First(o => o.Slot == place).Id);
        }

        Assert.Equal(places, state.Sponsors.Count);
    }

    [Fact]
    public void Sponsors_SignOnlyBeforeTheFirstRace()
    {
        var state = NewCareer();
        state.Rating = Gold;
        SimulateNext(state, new Random(1));

        Assert.Empty(CareerEngine.FreePlaces(state));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.SignSponsor(state, state.Offers[0].Id));
    }

    [Fact]
    public void Balance_AlwaysEqualsTheLedger()
    {
        var state = NewCareer();
        var random = new Random(5);
        CareerEngine.Hire(state, "Parker Thompson", 1);

        for (var i = 0; i < 6; i++)
        {
            SimulateNext(state, random);
        }

        Assert.Equal(state.Ledger.Sum(l => l.Amount), state.Money);
    }

    // ---------- Drivers ----------

    [Fact]
    public void StrongerDriversCostMore()
    {
        var byRating = CareerCatalog.Drivers.OrderBy(d => d.Rating).Select(d => CareerRules.SigningFee(d.Rating, 1)).ToList();

        Assert.Equal(byRating.OrderBy(f => f), byRating);
        Assert.True(CareerRules.Salary(95) > 10 * CareerRules.Salary(65));
    }

    [Fact]
    public void AHiredDriver_LeavesTheirOldCar_AndNobodyDrivesTwoCars()
    {
        var state = NewCareer();
        var ev = state.Events.First(e => e.Series == CareerCatalog.Wec);
        state.Money = 50_000_000;

        CareerEngine.Hire(state, "Alessio Rovera", 1);
        var grid = CareerEngine.BuildGrid(state, ev, 60);

        Assert.Equal("Test Team", Assert.Single(grid, c => c.Driver == "Alessio Rovera").Team);
        Assert.Contains(grid, c => c.Driver == "Simon Mann" && c.Team == "Vista AF Corse" && c.Crew.Count == 3);
        Assert.Equal(grid.Sum(c => c.Crew.Count), grid.SelectMany(c => c.Crew).Distinct().Count());

        CareerEngine.SignCrew(state, CareerEngine.SuggestCrew(state).Select(d => d.Name).ToList());
        Assert.Equal(5, state.Teammates.Count);
        Assert.Throws<InvalidOperationException>(() => CareerEngine.Hire(state, "Ben Tuck", 1));
    }

    [Fact]
    public void ReleasingADriver_LeavesTheOthersInTheirOwnCar()
    {
        var state = NewCareer();
        state.Garage.Add(new CareerCar());
        CareerEngine.Hire(state, "Parker Thompson", 1);
        CareerEngine.Hire(state, "Ben Tuck", 1);
        state.Garage[2].Wear[CarPart.Engine] = 55;

        CareerEngine.Release(state, "Parker Thompson");

        Assert.Equal(2, Assert.Single(state.Teammates).Car);
        Assert.Equal(55, state.Garage[2].Wear[CarPart.Engine]);
        Assert.Equal(3, state.Garage.Count);
    }

    // ---------- Grid ----------

    [Theory]
    [InlineData(12)]
    [InlineData(24)]
    [InlineData(60)]
    public void Grid_FitsTheCapacity_KeepsTheTeam_AndLeadsWithTheFastestClass(int capacity)
    {
        var state = NewCareer();
        var ev = state.Events.First(e => e.Circuit == "Circuit de la Sarthe");

        var grid = CareerEngine.BuildGrid(state, ev, capacity);

        Assert.True(grid.Count <= capacity);
        Assert.Contains(grid, c => c.IsPlayer);
        Assert.Equal(3, grid.Select(c => c.Class).Distinct().Count());
        Assert.Equal(grid.Select(c => c.Class).OrderDescending(), grid.Select(c => c.Class));
    }

    [Fact]
    public void Grid_FollowsQualifyingWithinTheClass()
    {
        var state = NewCareer();
        var ev = state.Events.First(e => e.Series == CareerCatalog.Wec);
        ev.Qualifying = ["Test Player", .. CareerEngine.BuildGrid(state, ev, 24).Where(c => !c.IsPlayer).Select(c => c.Driver)];

        Assert.True(CareerEngine.BuildGrid(state, ev, 24).First(c => c.Class == CareerClass.Gt3).IsPlayer);
    }

    // ---------- Wear ----------

    [Fact]
    public void Parts_WearFasterInLongerRaces_AndWithAHarderEngine()
    {
        var normal = new CareerCar();
        var hard = new CareerCar { EngineSpec = EngineSpec.Performance, EngineMode = EngineMode.Push };

        Assert.True(CareerRules.RaceWear(normal, CarPart.Engine, 24 * 60) > CareerRules.RaceWear(normal, CarPart.Engine, 100) * 3);
        Assert.True(CareerRules.RaceWear(hard, CarPart.Engine, 360) > CareerRules.RaceWear(normal, CarPart.Engine, 360) * 1.5);
    }

    [Fact]
    public void WornParts_CostPowerAndWeight_AndNewOnesMatchTheRivals()
    {
        var car = new CareerCar();
        Assert.Equal((0, CareerRules.BaseRestrictor), CareerRules.Handicap(car));

        car.Wear[CarPart.Engine] = 90;
        car.Wear[CarPart.Brakes] = 90;
        var (ballast, restrictor) = CareerRules.Handicap(car);

        Assert.True(ballast > 10);
        Assert.True(restrictor > 8);
    }

    [Fact]
    public void ABrokenCar_StaysHome_UntilTheNewPartArrives()
    {
        var state = NewCareer();
        var ev = state.Events[0];
        state.Garage[0].Wear[CarPart.Gearbox] = 100;

        Assert.DoesNotContain(CareerEngine.BuildGrid(state, ev, 24), c => c.IsPlayer);

        var order = CareerEngine.OrderPart(state, CarPart.Gearbox, PartSource.Supplier);
        CareerEngine.Advance(state);

        Assert.DoesNotContain(CareerEngine.BuildGrid(state, ev, 24), c => c.IsPlayer);

        CareerEngine.Advance(state, order.Arrives.DayNumber - state.Today.DayNumber);

        Assert.Contains(CareerEngine.BuildGrid(state, ev, 24), c => c.IsPlayer);
    }

    [Fact]
    public void WithoutMoney_NothingCanBeBought_ButABrokenPartCanStillBeRepaired()
    {
        var state = NewCareer();
        state.Garage[0].Wear[CarPart.Gearbox] = 100;
        state.Money = 0;

        Assert.Throws<InvalidOperationException>(() => CareerEngine.OrderPart(state, CarPart.Gearbox, PartSource.Supplier));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.BuyCar(state));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.Hire(state, "Parker Thompson", 1));
        CareerEngine.RepairPart(state, CarPart.Gearbox);

        Assert.Equal(0, state.Money);
        Assert.Equal(CareerRules.RepairedWear, state.Garage[0].Wear[CarPart.Gearbox]);
        Assert.True(state.Garage[0].CanRace);
    }

    // ---------- Results ----------

    [Fact]
    public void ADrivenRace_EarnsRating_ASimulatedOneDoesNot()
    {
        var driven = NewCareer();
        var simulated = NewCareer();

        CareerEngine.FinishEvent(driven, driven.Events[0], PlayerFinishes(driven, driven.Events[0], 2), false, new Random(1));
        CareerEngine.FinishEvent(simulated, simulated.Events[0], PlayerFinishes(simulated, simulated.Events[0], 2), true, new Random(1));

        Assert.True(driven.Rating > 60);
        Assert.Equal(60, simulated.Rating);
    }

    [Fact]
    public void Points_FollowEachSeries_AndACarThatStoppedEarlyGetsNone()
    {
        Assert.Equal(350, CareerRules.Points("imsa", 1, 100));
        Assert.Equal(25, CareerRules.Points("wec", 1, 360));
        Assert.Equal(50, CareerRules.Points("wec", 1, 1440));
        Assert.Equal(38, CareerRules.Points("wec", 1, 600));
        Assert.Equal(25, CareerRules.Points("elms", 1, 240));

        var state = NewCareer();
        var ev = state.Events.First(e => e.Series == CareerCatalog.Imsa);
        var rows = PlayerFinishes(state, ev, 3);
        rows[2].Laps = 5;
        CareerEngine.FinishEvent(state, ev, rows, false, new Random(1));

        Assert.Equal(0, rows[2].Points);
        Assert.Equal(350, rows[0].Points);
    }

    [Fact]
    public void Withdrawing_CostsNothing_AndTheOthersStillScore()
    {
        var state = NewCareer();
        var ev = state.Events[0];

        CareerEngine.Withdraw(state, ev, new Random(1));

        // The days until the race still pass, so the sponsors pay; nothing else is booked.
        Assert.All(state.Ledger, l => Assert.True(l.Kind is LedgerKind.StartingBudget or LedgerKind.SponsorWeekly));
        Assert.Equal(CareerEventStatus.Withdrawn, ev.Status);
        Assert.DoesNotContain(CareerEngine.DriverStandings(state, ev.Series, CareerClass.Gt3), s => s.IsPlayer);
        Assert.NotEmpty(CareerEngine.DriverStandings(state, ev.Series, CareerClass.Gt3));
    }

    // ---------- Content, saving and importing ----------

    [Fact]
    public void Matcher_FindsTheRealCarAmongLookalikes()
    {
        CarOptionModel[] cars =
        [
            new("rss_gtm_furiano_96_v6", "GT-M Furiano 96 V6"), new("rss_mpl_furiano_v6", "Ferrari 499P"),
            new("rss_gtm_adonis_v8_evo", "GT-M Adonis V8 Evo"), new("rss_mpl_adonis_v12", "Aston Martin Valkyrie AMR-LMH"),
            new("urd_loire07_21", "URD Loire 07 2021"), new("porsche_963_lmu", "Porsche 963 LMDh")
        ];

        string? Car(string key) => CareerContentMatcher.FindCar(CareerCatalog.FindModel(key)!, cars);

        Assert.Equal("rss_gtm_furiano_96_v6", Car("ferrari-296"));
        Assert.Equal("rss_mpl_furiano_v6", Car("ferrari-499p"));
        Assert.Equal("rss_gtm_adonis_v8_evo", Car("aston-vantage"));
        Assert.Equal("rss_mpl_adonis_v12", Car("aston-valkyrie"));
        Assert.Equal("urd_loire07_21", Car("oreca-07"));
        Assert.Equal("porsche_963_lmu", Car("porsche-963"));
        Assert.Null(Car("ford-mustang"));
    }

    private static CareerService Service(TestDb db)
    {
        var context = db.CreateContext();
        return new CareerService(new CareerRepository(context), new QuickRaceRepository(context),
            new FakeContentService(), new FakeTrackService(), new CareerChangeNotifier(),
            new MulticlassRace.Services.Championships.SeasonCompletionNotifier());
    }

    [Fact]
    public async Task ImportedRace_ScoresOnce_AndIsSeenByAPageThatWasAlreadyOpen()
    {
        using var db = new TestDb();
        var page = Service(db);
        var worker = Service(db);
        var state = await page.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" });
        var ev = state.Events[0];
        var grid = CareerEngine.BuildGrid(state, ev, 10).OrderByDescending(c => c.IsPlayer).ToList();

        await page.UpdateAsync(state.Id, s => s.Launch = new CareerLaunch
        {
            EventId = ev.Id,
            Crews = grid.ToDictionary(c => c.Driver, c => c.Crew.ToList()),
            Snapshot = new QuickRaceLaunchSnapshot
            {
                LaunchedUtc = DateTime.UtcNow,
                Cars = grid.Select((c, i) => new QuickRaceLaunchCar
                {
                    Index = i,
                    DriverName = c.Driver,
                    Car = c.Model,
                    TeamName = c.Team,
                    ClassName = CareerCatalog.ClassName(c.Class, ev.Series),
                    ClassColor = CareerCatalog.ClassColor(c.Class),
                    IsHuman = c.IsPlayer
                }).ToList()
            }
        });

        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new
        {
            track = "x",
            players = grid.Select(c => new { name = c.Driver, car = c.Model, skin = "" }),
            penalties = grid.Select((_, i) => i == 1 ? 30 : 0),
            sessions = new[]
            {
                new
                {
                    type = 3,
                    lapsCount = 10,
                    lapstotal = grid.Select(_ => 10),
                    raceResult = Enumerable.Range(0, grid.Count)
                }
            }
        }));

        try
        {
            Assert.True(await worker.OwnsResultAsync());
            Assert.Equal(grid.Count, await worker.ImportResultAsync(file, SessionType.Race));
            await Assert.ThrowsAsync<InvalidOperationException>(() => worker.ImportResultAsync(file, SessionType.Race));
        }
        finally
        {
            File.Delete(file);
        }

        var seen = (await page.GetAsync(state.Id))!;
        var done = seen.Events[0];
        Assert.Equal(CareerEventStatus.Finished, done.Status);
        Assert.Equal(1, done.Results.Single(r => r.IsPlayer).ClassPosition);
        Assert.Equal(350, done.Results.Single(r => r.IsPlayer).Points);
        Assert.True(seen.Garage[0].Wear[CarPart.Engine] > 0);

        // The in-game app already placed the car behind the others; the seconds are kept to explain it.
        Assert.Equal((grid[1].Driver, 30), done.Results.Where(r => r.PenaltySeconds > 0).Select(r => (r.Driver, r.PenaltySeconds)).Single());
        Assert.Equal(grid[1].Crew, done.Results.Single(r => r.Driver == grid[1].Driver).Crew);
    }

    [Fact]
    public async Task AQuickRaceStartedAfterTheCareer_KeepsItsOwnResult()
    {
        using var db = new TestDb();
        var service = Service(db);
        var state = await service.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" });
        Assert.False(await service.OwnsResultAsync());

        await service.UpdateAsync(state.Id, s => s.Launch = new CareerLaunch
        {
            EventId = state.Events[0].Id,
            Snapshot = new QuickRaceLaunchSnapshot { LaunchedUtc = DateTime.UtcNow.AddMinutes(-5) }
        });
        await new QuickRaceRepository(db.CreateContext()).SaveLaunchJsonAsync(
            QuickRaceJson.Serialize(new QuickRaceLaunchSnapshot { LaunchedUtc = DateTime.UtcNow }));

        Assert.False(await service.OwnsResultAsync());
    }

    // ---------- Launch ----------

    [Fact]
    public async Task Launch_WritesTheCareerGrid_WithTheWornCarHeldBack()
    {
        using var game = new RaceServiceFixture();
        game.Tracks.PitCount = 20;
        var service = Service(game.Db);
        var career = await service.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" });

        int restrictor = 0, ballast = 0;
        await service.UpdateAsync(career.Id, s =>
        {
            foreach (var model in CareerCatalog.Models)
            {
                s.Cars[model.Key] = "car_" + model.Key;
            }

            s.Settings.Practice = s.Settings.Qualifying = false;

            while (!s.IsRaceWeek)
            {
                CareerEngine.Advance(s, 7);
            }

            s.Tracks[s.NextEvent!.Circuit] = new CareerTrack { TrackName = "daytona" };
            s.Garage[0].Wear[CarPart.Engine] = 95;
            s.Garage[0].Wear[CarPart.Suspension] = 95;
            (ballast, restrictor) = CareerRules.Handicap(s.Garage[0]);
        });

        var services = new ServiceCollection();
        services.AddScoped(_ => game.Db.CreateContext());
        services.AddScoped<IAssettoCorsaGameConfigRepository, AssettoCorsaGameConfigRepository>();
        using var provider = services.BuildServiceProvider();
        var resolver = new AssettoCorsaPathResolver(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AssettoCorsaPathResolver>.Instance);

        await new CareerLauncher(service, new FakeContentService(), game.Tracks, game.Launcher, game.LaunchTracker, resolver,
            new FakeGameConfigService(), new FakeSteamStatusService(), new ServiceRegistrationTests.TestEnvironment()).LaunchAsync(career.Id, SessionType.Race, cutGrid: true);

        var ini = Assert.Single(game.Launcher.Launches).RaceIni.Replace("\r\n", "\n");
        var player = ini.Split("[CAR_0]")[1].Split("\n[")[0];
        var rival = ini.Split("[CAR_1]")[1].Split("\n[")[0];

        Assert.True(restrictor > CareerRules.BaseRestrictor && ballast > 0);
        Assert.Contains("DRIVER_NAME=Test Player", player);
        Assert.Contains($"RESTRICTOR={restrictor}\n", player);
        Assert.Contains($"BALLAST={ballast}\n", player);
        Assert.Contains($"RESTRICTOR={CareerRules.BaseRestrictor}\n", rival);
        Assert.Contains("CARS=19\n", ini);
        var manifest = Assert.Single(game.Launcher.SessionManifests)!;
        Assert.Contains("GTD", manifest);
        using var session = JsonDocument.Parse(manifest);
        Assert.True(session.RootElement.GetProperty("career").GetBoolean());
        Assert.All(session.RootElement.GetProperty("crews").EnumerateArray().Where(c => c.GetProperty("index").GetInt32() > 0),
            c => Assert.Equal(CareerRules.CrewSize, c.GetProperty("drivers").GetArrayLength()));
        Assert.Equal(19, (await service.GetAsync(career.Id))!.Launch!.Snapshot.Cars.Count);
    }
}
