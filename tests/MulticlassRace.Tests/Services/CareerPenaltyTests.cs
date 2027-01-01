using System.Text.Json;
using MulticlassRace.Models;
using MulticlassRace.Repositories;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.Championships;
using MulticlassRace.Services.QuickRace;
using MulticlassRace.Tests.Support;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

/// <summary>What a career race costs a crew that ignored the driving time limit. The player's car is always index 0.</summary>
public class CareerPenaltyTests
{
    private const int LowestPrize = 11;

    /// <summary>The first race of a new career, imported from a result file as the in-game app writes it.</summary>
    private static async Task<(CareerState Before, CareerState After, int Trophies)> Import(
        int cars, int[] order, int[]? penalties = null, bool[]? disqualified = null, Action<CareerState>? change = null)
    {
        using var db = new TestDb();
        var context = db.CreateContext();
        var service = new CareerService(
            new CareerRepository(context), new QuickRaceRepository(context), new FakeContentService(), new FakeTrackService(),
            new CareerChangeNotifier(), new SeasonCompletionNotifier());
        var id = (await service.CreateAsync(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" })).Id;
        List<CareerGridCar> grid = [];

        await service.UpdateAsync(id, state =>
        {
            var ev = state.Events[0];
            grid = CareerEngine.BuildGrid(state, ev, 60)
                .Where(c => c.Class == state.Class)
                .OrderByDescending(c => c.IsPlayer)
                .Take(cars)
                .ToList();
            ev.Qualifying = grid.Select(c => c.Driver).ToList();
            state.Launch = new CareerLaunch
            {
                EventId = ev.Id,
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
            };
            change?.Invoke(state);
        });
        var before = (await service.GetAsync(id))!;

        var result = new Dictionary<string, object>
        {
            ["track"] = "x",
            ["players"] = grid.Select(c => new { name = c.Driver, car = c.Model, skin = "" }),
            // The player drove one lap more than everyone else.
            ["sessions"] = new[] { new { type = 3, lapsCount = 21, lapstotal = grid.Select((_, i) => i == 0 ? 21 : 20), raceResult = order } }
        };

        if (penalties is not null)
        {
            result["penalties"] = penalties;
        }

        if (disqualified is not null)
        {
            result["disqualified"] = disqualified;
        }

        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(result));

        try
        {
            await service.ImportResultAsync(file, SessionType.Race);
        }
        finally
        {
            File.Delete(file);
        }

        return (before, (await service.GetAsync(id))!, db.CreateContext().Achievements.Count());
    }

    private static CareerResultRow Player(CareerState state) => state.Events[0].Results.Single(r => r.IsPlayer);

    private static CareerStanding Standing(CareerState state)
        => CareerEngine.DriverStandings(state, state.Events[0].Series, state.Class).Single(s => s.IsPlayer);

    [Fact]
    public async Task TimePenalty_CostsThePlayerPlacesAndPoints_AlsoWithMoreLaps()
    {
        var (_, clean, _) = await Import(5, [0, 1, 2, 3, 4]);
        var (_, late, _) = await Import(5, [1, 2, 0, 3, 4], penalties: [30, 0, 0, 0, 0], disqualified: new bool[5]);

        Assert.Equal((1, 0, false), (Player(clean).ClassPosition, Player(clean).PenaltySeconds, Player(clean).Disqualified));
        Assert.Equal((3, 30, false), (Player(late).ClassPosition, Player(late).PenaltySeconds, Player(late).Disqualified));
        Assert.True(Player(late).Points < Player(clean).Points);
        Assert.True(late.Events[0].Report!.Prize < clean.Events[0].Report!.Prize);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(3)]
    [InlineData(1)]
    public async Task Disqualified_IsLastWithoutPointsWinOrTrophy_HoweverSmallTheClass(int cars)
    {
        var order = Enumerable.Range(1, cars - 1).Append(0).ToArray();
        var (before, after, trophies) = await Import(
            cars, order, [120, .. new int[cars - 1]], [true, .. new bool[cars - 1]]);
        var player = Player(after);

        Assert.Equal(cars, player.ClassPosition);
        Assert.True(player.Disqualified);
        Assert.Null(player.Place);
        // The points for the best qualifying are lost too.
        Assert.Equal(0, player.Points);
        Assert.Equal((0, 0), (Standing(after).Points, Standing(after).Wins));
        Assert.Equal(0, trophies);
        Assert.True(after.Reputation < before.Reputation);
        Assert.Equal(
            CareerRules.Prize(after.Class, LowestPrize, after.Events[0].RealMinutes),
            after.Events[0].Report!.Prize);
    }

    [Fact]
    public async Task Disqualified_IsLast_EvenWhenTheFileListsTheCarFirst()
    {
        var (_, after, _) = await Import(4, [0, 1, 2, 3], [120, 0, 0, 0], [true, false, false, false]);
        var rows = after.Events[0].Results.OrderBy(r => r.ClassPosition).ToList();

        Assert.True(rows[^1].IsPlayer);
        Assert.Equal([1, 2, 3, 4], rows.Select(r => r.ClassPosition));
        Assert.True(rows[0].Points > rows[1].Points);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task Disqualified_DoesNotCountTowardsASponsorGoal(bool disqualified, int progress)
    {
        var (_, after, _) = await Import(1, [0], [disqualified ? 120 : 0], [disqualified], state => state.Sponsors.Add(
            new SponsorDeal { Name = "Test Sponsor", Goal = SponsorGoal.Podiums, GoalCount = 5 }));

        Assert.Equal(progress, after.Sponsors.Single(s => s.Name == "Test Sponsor").GoalProgress);
    }
}
