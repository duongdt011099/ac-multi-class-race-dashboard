using System.Text.Json.Nodes;
using MulticlassRace.Models;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.QuickRace;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

/// <summary>Three drivers per car, their looks, and the cars and skins of every team.</summary>
public class CareerCrewTests
{
    private const string Mate = "Parker Thompson";

    private static CareerState NewCareer(int seed = 1) => CareerEngine.Create(
        new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" }, new Random(seed));

    private static CareerState WithCrews()
    {
        var state = NewCareer();
        CareerEngine.SignCrew(state, CareerEngine.SuggestCrew(state).Select(d => d.Name).ToList());
        return state;
    }

    private static void SimulateNext(CareerState state, Random random)
    {
        var ev = state.NextEvent!;
        state.Garage[0].Wear.Clear();
        CareerEngine.FinishEvent(state, ev, CareerEngine.Simulate(state, ev, CareerEngine.BuildGrid(state, ev, 60), random), true, random);
    }

    private static void NobodyDrivesTwice(CareerEvent ev)
    {
        var names = ev.Results.SelectMany(r => r.Drivers).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    // ---------- Seats ----------

    [Fact]
    public void Catalog_HasThreeDriversForEveryCar_AndNobodyTwiceInASeries()
        => Assert.All(CareerCatalog.Series, series =>
        {
            Assert.All(series.Entries, e => Assert.Equal(CareerRules.CrewSize, e.Drivers.Length));
            Assert.Distinct(series.Entries.SelectMany(e => e.Drivers));
        });

    [Fact]
    public void ANewTeam_NeedsFiveDrivers_AndCanFillEverySeatAtOnce()
    {
        var state = NewCareer();
        Assert.Equal(5, CareerEngine.FreeSeats(state));
        Assert.True(CareerEngine.NeedsDrivers(state));
        var before = state.Money;

        CareerEngine.SignCrew(state, CareerEngine.SuggestCrew(state).Select(d => d.Name).ToList());

        Assert.False(CareerEngine.NeedsDrivers(state));
        Assert.Equal((2, 3), (CareerEngine.CrewOf(state, 0).Count, CareerEngine.CrewOf(state, 1).Count));
        Assert.InRange(state.Money, before * 3 / 4, before - 1);
        Assert.All(CareerEngine.BuildGrid(state, state.Events[0], 60), c => Assert.Equal(CareerRules.CrewSize, c.Crew.Count));
    }

    [Fact]
    public void ACarWithoutDrivers_StaysAtHome_ButTheOwnCarNeedsItsCrew()
    {
        var state = WithCrews();

        foreach (var mate in CareerEngine.CrewOf(state, 1))
        {
            CareerEngine.Release(state, mate.Name);
        }

        Assert.Equal(0, CareerEngine.MissingDrivers(state));
        Assert.Single(CareerEngine.BuildGrid(state, state.Events[0], 60), c => c.IsTeam);

        CareerEngine.Release(state, CareerEngine.CrewOf(state, 0)[0].Name);
        Assert.Equal(1, CareerEngine.MissingDrivers(state));
    }

    [Fact]
    public void MovingADriver_ToAFullCar_SwapsSeats()
    {
        var state = WithCrews();
        var mover = CareerEngine.CrewOf(state, 1)[0].Name;

        CareerEngine.MoveDriver(state, mover, 0);

        Assert.Contains(CareerEngine.CrewOf(state, 0), t => t.Name == mover);
        Assert.Equal((2, 3), (CareerEngine.CrewOf(state, 0).Count, CareerEngine.CrewOf(state, 1).Count));
    }

    [Fact]
    public void TheWholeCrew_SharesTheResult_AndThePoints()
    {
        var state = WithCrews();
        var random = new Random(2);
        SimulateNext(state, random);
        SimulateNext(state, random);

        Assert.All(state.Events.Where(e => e.Results.Count > 0), NobodyDrivesTwice);
        var table = CareerEngine.DriverStandings(state, state.Events[0].Series, state.Class);
        var player = table.Single(s => s.IsPlayer);

        foreach (var mate in CareerEngine.CrewOf(state, 0))
        {
            var row = table.Single(s => s.Name == mate.Name);
            Assert.Equal((player.Position, player.Points), (row.Position, row.Points));
        }
    }

    // ---------- Careers from before the crews ----------

    /// <summary>A career as it was saved before: one driver per car, a higher salary, no crews in the results.</summary>
    private static CareerState OldCareer()
    {
        var state = NewCareer();
        CareerEngine.Hire(state, Mate, 1);
        var random = new Random(4);

        for (var i = 0; i < 3; i++)
        {
            SimulateNext(state, random);
        }

        var json = JsonNode.Parse(QuickRaceJson.Serialize(state))!.AsObject();
        json.Remove(nameof(CareerState.HasCrews));

        foreach (var mate in json[nameof(CareerState.Teammates)]!.AsArray())
        {
            mate!.AsObject().Remove(nameof(CareerTeammate.Car));
            mate[nameof(CareerTeammate.Salary)] = 50_000;
        }

        foreach (var row in json[nameof(CareerState.Events)]!.AsArray().SelectMany(e => e![nameof(CareerEvent.Results)]!.AsArray()))
        {
            row!.AsObject().Remove(nameof(CareerResultRow.Crew));
        }

        return QuickRaceJson.TryDeserialize<CareerState>(json.ToJsonString())!;
    }

    [Fact]
    public void AnOldCareer_GetsFreeSignings_AndTheRealCrewsOfItsRivals()
    {
        var state = OldCareer();
        var before = CareerEngine.TeamStandings(state, CareerCatalog.Imsa, state.Class).Select(t => (t.Name, t.Points)).ToList();

        CareerEngine.UpgradeCrews(state);

        Assert.Equal((4, 4), (state.FreeSignings, CareerEngine.MissingDrivers(state)));
        Assert.Equal(CareerRules.RoundPay(50_000 * CareerRules.CrewPay), state.Teammates[0].Salary);
        Assert.Equal(before, CareerEngine.TeamStandings(state, CareerCatalog.Imsa, state.Class).Select(t => (t.Name, t.Points)));

        foreach (var ev in state.Events.Where(e => e.Results.Count > 0))
        {
            NobodyDrivesTwice(ev);
            Assert.All(ev.Results.Where(r => !r.IsTeam), r => Assert.Equal(CareerRules.CrewSize, r.Drivers.Count));
            Assert.All(ev.Results.Where(r => r.IsTeam), r => Assert.Single(r.Drivers));
        }

        var money = state.Money;
        CareerEngine.SignCrew(state, CareerEngine.SuggestCrew(state).Select(d => d.Name).ToList());
        Assert.Equal((money, 0, 0), (state.Money, state.FreeSignings, CareerEngine.FreeSeats(state)));
    }

    // ---------- Cars and skins ----------

    [Fact]
    public void EveryCar_HasItsOwnSkin_UntilTheModelChanges()
    {
        var state = NewCareer();
        state.TeamSkin = "blue";
        CareerEngine.UpgradeSkins(state);
        Assert.Null(state.TeamSkin);
        Assert.All(state.Garage, c => Assert.Equal("blue", c.Skin));

        state.Garage[1].Skin = "red";
        string[] installed = ["first", "blue", "red"];
        Assert.Equal(("blue", "red"), (CareerEngine.TeamSkin(state, 0, installed), CareerEngine.TeamSkin(state, 1, installed)));
        Assert.Equal("first", CareerEngine.TeamSkin(state, 1, ["first", "blue"]));

        CareerEngine.SetTeamCar(state, "another_car", "Another Car");
        Assert.All(state.Garage, c => Assert.Null(c.Skin));
        Assert.Equal("Another Car", CareerEngine.CarName(state, state.TeamModel));
    }

    [Fact]
    public void ARival_KeepsTheCarChosenForIt_InEveryRace()
    {
        var state = NewCareer();
        CareerCatalog.Models.ToList().ForEach(m => state.Cars[m.Key] = "car_" + m.Key);
        var rivals = CareerEngine.Rivals(state);
        Assert.Distinct(rivals.Select(r => r.Key));

        CareerEngine.SetLivery(state, rivals[0].Key, new CareerLivery { Car = "chosen_car", Skin = "red" });

        var cars = state.Events.SelectMany(e => CareerEngine.BuildGrid(state, e, 60)).Where(c => c.LiveryKey == rivals[0].Key).ToList();
        Assert.NotEmpty(cars);
        Assert.All(cars, c => Assert.Equal("chosen_car", CareerLauncher.InstalledCar(state, c, CareerLauncher.CarIds(state, [c]))));

        CareerEngine.SetLivery(state, rivals[0].Key, new CareerLivery());
        Assert.Empty(state.Liveries);
    }

    [Fact]
    public void ChangingAModelInSetup_LeavesTheOwnCarAlone()
    {
        var state = NewCareer();
        var model = CareerEngine.DefaultModel(state);
        (state.TeamModel, state.Cars[model]) = (model, "own_car");

        CareerEngine.SetModelCar(state, model, "rival_car");

        Assert.Equal(("own_car", "rival_car"), (state.Cars[state.TeamModel], state.Cars[model]));
    }

    // ---------- Looks and photos ----------

    [Fact]
    public void ADriverWithoutADesign_AlwaysLooksTheSame()
    {
        Assert.Equivalent(CareerLooks.Of("Kamui Kobayashi", "Japan"), CareerLooks.Of("Kamui Kobayashi", "Japan"));
        Assert.Equal("asian", CareerLooks.Of("Kamui Kobayashi", "Japan").Face);
        Assert.True(CareerLooks.Of("Lilou Wadoux", "France").Female);

        Assert.All(Enumerable.Range(0, 50).Select(i => CareerLooks.Random(new Random(i))), look =>
        {
            Assert.Contains(look.Face, CareerLooks.Faces);
            Assert.Contains(look.Hair, CareerLooks.Hairs);
            Assert.Contains(look.HairColor, CareerLooks.HairColors);
        });
    }

    [Fact]
    public void Photos_NameTheirAuthor_AndAnUnknownDriverGetsTheNeutralPicture()
    {
        var photos = CareerCatalog.Drivers.Select(d => CareerPhotos.Find(d.Name)).OfType<CareerPhoto>().ToList();

        Assert.NotEmpty(photos);
        Assert.All(photos, p => Assert.False(string.IsNullOrWhiteSpace(p.Author) || string.IsNullOrWhiteSpace(p.Licence)));
        Assert.Equal(CareerPhotos.Unknown, CareerPhotos.Url("Test Player"));
        Assert.EndsWith("unknown.png", CareerPhotos.DiskPath("root", "Test Player"));
    }
}
