using MulticlassRace.Models;
using MulticlassRace.Services.Career;
using MulticlassRace.Services.QuickRace;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

/// <summary>Parts that are ordered or built, automatic repairs and the team's facilities.</summary>
public class CareerGarageTests
{
    private const string Mate = "Parker Thompson";

    private static readonly HashSet<CarPart> AllParts = [.. Enum.GetValues<CarPart>()];

    private static CareerState NewCareer(long money = 5_000_000)
    {
        var state = CareerEngine.Create(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team" }, new Random(1));
        state.Money = money;
        return state;
    }

    private static CareerEvent RaceNext(CareerState state)
    {
        while (!state.IsRaceWeek)
        {
            CareerEngine.Advance(state);
        }

        var random = new Random(4);
        var ev = state.NextEvent!;
        CareerEngine.FinishEvent(state, ev, CareerEngine.Simulate(state, ev, CareerEngine.BuildGrid(state, ev, 24), random), true, random);
        return ev;
    }

    // ---------- Orders ----------

    [Fact]
    public void ImportantParts_TakeLonger_AndLogisticsSavesDays()
    {
        CarPart[] byImportance = [CarPart.Engine, CarPart.Gearbox, CarPart.Suspension, CarPart.Brakes, CarPart.Electronics];
        var days = byImportance.Select(p => CareerRules.ShippingDays(p, 0)).ToList();

        Assert.Equal(days.OrderDescending(), days);
        Assert.Equal(days.Count, days.Distinct().Count());
        Assert.All(byImportance, p => Assert.True(CareerRules.ShippingDays(p, CareerRules.MaxFacilityLevel) < CareerRules.ShippingDays(p, 0)));
    }

    [Fact]
    public void AnOrderedPart_IsPaidNow_AndFittedOnTheDayItArrives()
    {
        var state = NewCareer();
        state.Garage[0].Wear[CarPart.Engine] = 70;
        var before = state.Money;

        var order = CareerEngine.OrderPart(state, CarPart.Engine, PartSource.Supplier, EngineSpec.Performance);

        Assert.Equal(before - order.Price, state.Money);
        Assert.Equal(PartStage.Packing, order.Stage(state.Today));
        Assert.Equal(PartStage.Shipping, order.Stage(order.Ships));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.OrderPart(state, CarPart.Engine, PartSource.Supplier));

        CareerEngine.Advance(state, order.Arrives.DayNumber - state.Today.DayNumber - 1);
        Assert.Equal((70d, EngineSpec.Standard), (state.Garage[0].Wear[CarPart.Engine], state.Garage[0].EngineSpec));

        CareerEngine.Advance(state);
        Assert.Equal((0d, EngineSpec.Performance), (state.Garage[0].Wear[CarPart.Engine], state.Garage[0].EngineSpec));
        Assert.Empty(state.Orders);

        var notice = state.Notices.Single(n => n.Kind == CareerNoticeKind.PartFitted);
        Assert.Equal((CarPart.Engine, 30), (notice.Part, notice.Before));
    }

    [Fact]
    public void OwnParts_NeedAWorkshopOfTheirLevel_AndAFreeBench()
    {
        var state = NewCareer();
        Assert.Throws<InvalidOperationException>(() => CareerEngine.OrderPart(state, CarPart.Engine, PartSource.Workshop, level: 1));

        state.Facilities[CareerFacility.Workshop] = 2;
        Assert.Throws<InvalidOperationException>(() => CareerEngine.OrderPart(state, CarPart.Engine, PartSource.Workshop, level: 3));

        var order = CareerEngine.OrderPart(state, CarPart.Gearbox, PartSource.Workshop, level: 2);
        Assert.Equal(PartStage.Building, order.Stage(state.Today));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.OrderPart(state, CarPart.Brakes, PartSource.Workshop, level: 1));

        CareerEngine.Advance(state, order.Arrives.DayNumber - state.Today.DayNumber);
        Assert.Equal(2, state.Garage[0].Levels[CarPart.Gearbox]);
        Assert.Equal(1, CareerEngine.FreeBenches(state));
    }

    [Fact]
    public void ADevelopedPart_WearsLess_AndMakesTheCarFaster()
    {
        var standard = new CareerCar();
        var developed = new CareerCar { Levels = AllParts.ToDictionary(p => p, _ => CareerRules.MaxFacilityLevel) };

        Assert.True(CareerRules.RaceWear(developed, CarPart.Engine, 360) < CareerRules.RaceWear(standard, CarPart.Engine, 360));
        Assert.True(CareerRules.Handicap(developed).Restrictor < CareerRules.Handicap(standard).Restrictor);
    }

    // ---------- Automatic repairs ----------

    [Fact]
    public void AutoRepair_OnlyLooksAfterTheChosenPart()
    {
        var state = NewCareer();
        CareerEngine.SetAutoRepair(state, CarPart.Brakes, true);
        state.Garage[0].Wear[CarPart.Brakes] = state.Garage[0].Wear[CarPart.Engine] = 54;

        var report = RaceNext(state).Report!;

        Assert.Equal(CarPart.Brakes, Assert.Single(report.Repaired).Part);
        Assert.Equal(CareerRules.RepairedWear, state.Garage[0].Wear[CarPart.Brakes]);
        Assert.Contains(report.Worn, w => w.Part == CarPart.Engine);
        Assert.DoesNotContain(report.Worn, w => w.Part == CarPart.Brakes);

        CareerEngine.SetAutoRepair(state, CarPart.Brakes, false);
        state.Garage[0].Wear[CarPart.Brakes] = 60;
        CareerEngine.Advance(state);
        Assert.Equal(60, state.Garage[0].Wear[CarPart.Brakes]);
    }

    [Fact]
    public void AutoRepair_StartsWithTheWorstPart_AndWaitsForMoney()
    {
        var state = NewCareer();
        var wear = state.Garage[0].Wear;
        (wear[CarPart.Engine], wear[CarPart.Brakes], wear[CarPart.Gearbox]) = (90, 60, CareerRules.AutoRepairFrom - 1);

        var plan = CareerEngine.PlanRepairs(state, AllParts);
        Assert.Equal([CarPart.Engine, CarPart.Brakes], plan.Select(p => p.Part));

        // Enough for the brakes only.
        state.Money = plan[1].Price;
        CareerEngine.SetAutoRepair(state, CarPart.Engine, true);
        CareerEngine.SetAutoRepair(state, CarPart.Brakes, true);
        Assert.Equal((0, 90, CareerRules.RepairedWear), (state.Money, wear[CarPart.Engine], wear[CarPart.Brakes]));

        state.Money = 5_000_000;
        CareerEngine.Advance(state);
        Assert.Equal(CareerRules.RepairedWear, wear[CarPart.Engine]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void AutoRepair_SkipsAPartWhoseReplacementArrivesInTime(int daysAfterTheRace, int repairs)
    {
        var state = NewCareer();
        state.Garage[0].Wear[CarPart.Brakes] = 80;
        CareerEngine.OrderPart(state, CarPart.Brakes, PartSource.Supplier).Arrives = state.NextEvent!.Date.AddDays(daysAfterTheRace);

        Assert.Equal(repairs, CareerEngine.PlanRepairs(state, AllParts).Count);
    }

    [Fact]
    public void AutoRepair_GetsABrokenCarBackOnTrack_EvenWithoutMoney()
    {
        var state = NewCareer(money: 10);
        state.Garage[0].Wear[CarPart.Brakes] = state.Garage[0].Wear[CarPart.Engine] = 100;

        foreach (var part in AllParts)
        {
            CareerEngine.SetAutoRepair(state, part, true);
        }

        Assert.True(state.Garage[0].CanRace);
        Assert.Equal(0, state.Money);
    }

    // ---------- Facilities ----------

    [Fact]
    public void AFacility_TakesTimeToBuild_AndOnlyWorksWhenItIsReady()
    {
        var state = NewCareer();
        CareerEngine.Build(state, CareerFacility.Workshop);
        var project = CareerEngine.ProjectOf(state, CareerFacility.Workshop)!;

        Assert.Equal(CareerRules.ConstructionDays(1), project.Ready.DayNumber - state.Today.DayNumber);
        Assert.Throws<InvalidOperationException>(() => CareerEngine.Build(state, CareerFacility.Workshop));

        state.Today = project.Ready.AddDays(-2);
        state.Events.ForEach(e => (e.Date, e.PracticeDate, e.QualifyingDate) = (e.Date.AddDays(60), e.PracticeDate?.AddDays(60), e.QualifyingDate.AddDays(60)));
        CareerEngine.Advance(state);
        Assert.Equal((0, 0.95), (CareerEngine.LevelOf(state, CareerFacility.Workshop), Math.Round(project.Progress(state.Today), 2)));

        CareerEngine.Advance(state);
        Assert.Equal(1, CareerEngine.LevelOf(state, CareerFacility.Workshop));
        Assert.Contains(state.Notices, n => n is { Kind: CareerNoticeKind.FacilityReady, Facility: CareerFacility.Workshop, Level: 1 });

        state.Facilities[CareerFacility.Workshop] = CareerRules.MaxFacilityLevel;
        Assert.Throws<InvalidOperationException>(() => CareerEngine.Build(state, CareerFacility.Workshop));
    }

    [Fact]
    public void Facilities_CostUpkeep_AndImproveReputationAndTeammatesEveryWeek()
    {
        var state = NewCareer();
        CareerEngine.Hire(state, Mate, 1);
        state.Settings.Practice = state.Settings.Qualifying = false;
        state.Events.RemoveAll(e => e.Date < new DateOnly(2027, 4, 1));
        state.Facilities[CareerFacility.Marketing] = state.Facilities[CareerFacility.Training] = 5;
        var (reputation, rating) = (state.Reputation, CareerEngine.RatingOf(state, Mate));

        CareerEngine.Advance(state, 7 * 10);

        Assert.Equal(reputation + 5, state.Reputation);
        Assert.InRange(CareerEngine.RatingOf(state, Mate), rating + 1, rating + CareerRules.MaxTraining);
        Assert.Contains(state.Notices, n => n is { Kind: CareerNoticeKind.DriverImproved, Driver: Mate });

        var upkeep = state.Ledger.Where(l => l.Kind == LedgerKind.Upkeep).ToList();
        Assert.Equal(10, upkeep.Count);
        Assert.All(upkeep, l => Assert.Equal(-CareerEngine.WeeklyUpkeep(state), l.Amount));
    }

    [Fact]
    public void Training_StopsAtItsLimits()
    {
        Assert.Equal(0, CareerRules.WeeklyTraining(0, 70, 0));
        Assert.Equal(0, CareerRules.WeeklyTraining(5, CareerRules.TrainingCeiling, 0));
        Assert.Equal(0, CareerRules.WeeklyTraining(5, 80, CareerRules.MaxTraining));
        Assert.True(CareerRules.WeeklyTraining(5, 65, 0) > CareerRules.WeeklyTraining(5, 90, 0));
    }

    // ---------- Saving ----------

    [Fact]
    public void OrdersAndFacilities_SurviveSaving_AndAnOldCareerHasNone()
    {
        var state = NewCareer();
        CareerEngine.OrderPart(state, CarPart.Brakes, PartSource.Supplier);
        CareerEngine.Build(state, CareerFacility.Logistics);
        CareerEngine.SetAutoRepair(state, CarPart.Gearbox, true);

        var saved = QuickRaceJson.TryDeserialize<CareerState>(QuickRaceJson.Serialize(state))!;
        Assert.Equal(state.Orders[0].Arrives, CareerEngine.OrderOf(saved, CarPart.Brakes)!.Arrives);
        Assert.Equal(1, CareerEngine.ProjectOf(saved, CareerFacility.Logistics)!.Level);
        Assert.Equal([CarPart.Gearbox], saved.AutoRepairs);

        var old = QuickRaceJson.TryDeserialize<CareerState>("""{ "Garage": [{}] }""")!;
        Assert.Empty(old.Orders);
        Assert.Empty(CareerEngine.WornParts(old));
        Assert.Equal(0, CareerEngine.LevelOf(old, CareerFacility.Training));
    }
}
