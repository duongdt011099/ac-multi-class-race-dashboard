using MulticlassRace.Models;
using MulticlassRace.Services.Career;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Tests.Services;

/// <summary>Drivers between teams, contract talks, the calendar choice and the starting class.</summary>
public class CareerTransferTests
{
    private const string Mate = "Parker Thompson";
    private const string Star = "Alessio Rovera";

    private static CareerState NewCareer(CareerClass cls = CareerClass.Gt3) => CareerEngine.Create(
        new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team", Class = cls }, new Random(1));

    private static CareerState RichCareer()
    {
        var state = NewCareer();
        state.Money = 50_000_000;
        state.Reputation = 100;
        return state;
    }

    private static CareerEvent RaceNext(CareerState state, int seed = 1)
    {
        var random = new Random(seed);
        var ev = state.NextEvent!;
        state.Garage[0] = new CareerCar();
        CareerEngine.FinishEvent(state, ev, CareerEngine.Simulate(state, ev, CareerEngine.BuildGrid(state, ev, 60), random), true, random);
        return ev;
    }

    private static CareerTransferOffer AddOffer(CareerState state, int? races)
    {
        var offer = new CareerTransferOffer { Driver = Mate, Team = "Vista AF Corse", Races = races, Fee = 100_000, Expires = state.Today.AddDays(14) };
        state.TransferOffers.Add(offer);
        return offer;
    }

    private static void FinishSeason(CareerState state)
    {
        while (state.NextEvent is not null)
        {
            RaceNext(state);
        }
    }

    // ---------- Seats and points ----------

    [Fact]
    public void ASignedDriver_IsReplacedInTheOldTeam_AndTakesTheCarBackWhenReleased()
    {
        var state = RichCareer();
        var ev = state.Events.First(e => e.Series == CareerCatalog.Wec);
        var cars = CareerEngine.BuildGrid(state, ev, 60).Count;

        CareerEngine.Hire(state, Star, 1);
        var change = CareerEngine.SeatChange(state, Star)!;
        var grid = CareerEngine.BuildGrid(state, ev, 60);

        Assert.Equal(cars + 1, grid.Count);
        Assert.Equal(change.Team, grid.Single(c => c.Driver == change.Driver).Team);

        CareerEngine.Release(state, Star);

        Assert.Equal(change.Team, CareerEngine.BuildGrid(state, ev, 60).Single(c => c.Driver == Star).Team);
        Assert.Empty(state.Replacements);
    }

    [Fact]
    public void AMovingDriver_KeepsTheirPoints_AndTheOldTeamKeepsItsOwn()
    {
        var state = RichCareer();
        var ev = RaceNext(state);
        var scorer = ev.Results.First(r => r.Class == CareerClass.Gt3 && r.ClassPosition == 1 && !r.IsTeam);
        long Driver() => CareerEngine.DriverStandings(state, ev.Series, CareerClass.Gt3).Single(s => s.Name == scorer.Driver).Points;
        long Team() => CareerEngine.TeamStandings(state, ev.Series, CareerClass.Gt3).Single(s => s.Name == scorer.Team).Points;
        var (driver, team) = (Driver(), Team());

        CareerEngine.Hire(state, scorer.Driver, 1);

        Assert.True(driver > 0);
        Assert.Equal((driver, team), (Driver(), Team()));
    }

    // ---------- Offers and loans ----------

    [Fact]
    public void SellingADriver_PaysTheFee_AndTheyRaceForTheOtherTeam()
    {
        var state = RichCareer();
        CareerEngine.Hire(state, Mate, 1);
        var before = state.Money;

        CareerEngine.AcceptOffer(state, AddOffer(state, races: null).Id);

        Assert.Equal(before + 100_000, state.Money);
        Assert.Empty(state.Teammates);
        Assert.Empty(state.TransferOffers);
        Assert.Equal(1, CareerEngine.FreeSeats(state));
        Assert.Equal("Vista AF Corse", CareerEngine.BuildGrid(state, state.Events.First(e => e.Series == CareerCatalog.Wec), 60).Single(c => c.Driver == Mate).Team);
    }

    [Fact]
    public void ALentDriver_ComesBackAfterTheAgreedRaces()
    {
        var state = RichCareer();
        CareerEngine.Hire(state, Mate, 1);

        CareerEngine.AcceptOffer(state, AddOffer(state, races: 2).Id);

        Assert.Equal(0, CareerEngine.FreeSeats(state));
        RaceNext(state);
        Assert.Empty(state.Teammates);
        var ev = RaceNext(state);
        Assert.Equal(Mate, Assert.Single(state.Teammates).Name);
        Assert.True(Assert.Single(ev.Report!.LoansEnded).ToPlayer);
    }

    [Fact]
    public void ABorrowedDriver_GoesHomeAfterTheAgreedRaces()
    {
        var state = RichCareer();

        CareerEngine.BorrowDriver(state, Star, 1);

        Assert.Equal("Test Team", CareerEngine.BuildGrid(state, state.NextEvent!, 60).Single(c => c.Driver == Star).Team);
        Assert.Equal(0, CareerEngine.MaxLoanRaces(state));
        RaceNext(state);
        Assert.Empty(state.Teammates);
        Assert.NotNull(CareerEngine.LoanTeam(state, Star));
    }

    [Fact]
    public void ARejectedOffer_ChangesNothing()
    {
        var state = RichCareer();
        CareerEngine.Hire(state, Mate, 1);

        CareerEngine.RejectOffer(state, AddOffer(state, races: null).Id);

        Assert.Empty(state.TransferOffers);
        Assert.Equal(Mate, Assert.Single(state.Teammates).Name);
    }

    // ---------- The end of a season ----------

    [Fact]
    public void AnExtendedDriver_StaysForTheNewYear_WhileSponsorsLeave()
    {
        var state = RichCareer();
        CareerEngine.Hire(state, Mate, 1);
        Assert.Throws<InvalidOperationException>(() => CareerEngine.Extend(state, Mate));
        FinishSeason(state);
        state.Reputation = 100;

        CareerEngine.Extend(state, Mate);
        CareerEngine.StartNextSeason(state, false, "elms", new Random(1));

        Assert.Equal(Mate, Assert.Single(state.Teammates).Name);
        Assert.Empty(state.Sponsors);
        Assert.Equal(new DateOnly(2028, 1, 1), state.Today);
        Assert.False(state.SeasonOver);
    }

    [Fact]
    public void ADriverSignedAfterTheLastRace_TakesTheCarOfTheOneWhoLeaves()
    {
        var state = RichCareer();
        CareerEngine.Hire(state, Mate, 1);
        FinishSeason(state);

        CareerEngine.Hire(state, "Ben Tuck", 1);
        CareerEngine.StartNextSeason(state, false, "elms", new Random(1));

        Assert.Equal("Ben Tuck", Assert.Single(state.Teammates).Name);
    }

    // ---------- Contract talks ----------

    [Fact]
    public void Talks_AFairOfferSigns_AnInsultCostsPatience_AndThenTheyLeave()
    {
        var state = RichCareer();
        var driver = CareerEngine.FindDriver(null, Mate)!;

        Assert.Equal(CareerOfferReply.Insulted, CareerEngine.Offer(state, Mate, 1, 0, 0));
        Assert.Equal(CareerOfferReply.LeftTheTable, CareerEngine.Offer(state, Mate, 1, 0, 0));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.Offer(state, Mate, 1, 0, 0));

        state.Today = state.Today.AddDays(CareerRules.TalkPauseDays);
        var reply = CareerEngine.Offer(state, Mate, 1, CareerRules.Salary(driver.Rating) * 2, CareerRules.SigningFee(driver.Rating, 1) * 2);

        Assert.Equal(CareerOfferReply.Accepted, reply);
        Assert.Single(state.Teammates);
    }

    [Fact]
    public void AStar_DoesNotTalkToAnUnknownTeam()
    {
        var state = NewCareer();
        state.Money = 50_000_000;

        Assert.False(CareerEngine.Demands(state, CareerEngine.FindDriver(null, "Max Verstappen")!).Met);
    }

    // ---------- Calendar ----------

    [Fact]
    public void SkippedRounds_LeaveTheSeason_AndSponsorsAskForLess()
    {
        var state = NewCareer();
        var goal = state.Sponsors[0].GoalCount;
        var imsa = state.Events.Where(e => e.Series == CareerCatalog.Imsa).ToList();
        imsa.ForEach(e => e.Skipped = true);

        CareerEngine.ConfirmCalendar(state);

        Assert.True(state.CalendarConfirmed);
        Assert.All(state.Events, e => Assert.Equal(CareerCatalog.Wec, e.Series));
        Assert.Equal(Enumerable.Range(1, state.Events.Count), state.Events.Select(e => e.Round));
        Assert.True(state.Sponsors[0].GoalCount < goal);
    }

    [Fact]
    public void AChampionship_NeedsThreeRoundsOrNone()
    {
        var state = NewCareer();
        state.Events.Where(e => e.Series == CareerCatalog.Imsa).Skip(2).ToList().ForEach(e => e.Skipped = true);

        Assert.NotNull(CareerEngine.CalendarProblem(state));
        Assert.Throws<InvalidOperationException>(() => CareerEngine.ConfirmCalendar(state));
    }

    // ---------- Starting ----------

    [Theory]
    [InlineData(CareerClass.Gt3)]
    [InlineData(CareerClass.Lmp2)]
    [InlineData(CareerClass.Hypercar)]
    public void ACareer_StartsInAnyClass_AsABronzeDriver(CareerClass cls)
    {
        var state = NewCareer(cls);

        Assert.Equal(cls, state.Class);
        Assert.Equal(CareerRules.StartingRating, state.Rating);
        Assert.Equal(CareerRules.BackersFor(cls)[0].Budget, state.Money);
        Assert.Contains(CareerEngine.BuildGrid(state, state.NextEvent!, 60), c => c.IsPlayer && c.Class == cls);
    }

    [Theory]
    [InlineData("Max Verstappen", "Test Team")]
    [InlineData("Test Player", "team wrt")]
    [InlineData(" ", "Test Team")]
    [InlineData("Test Player", "")]
    public void TheNames_AreRequired_AndCannotBeThoseOfARival(string driver, string team)
        => Assert.Throws<InvalidOperationException>(() =>
            CareerEngine.Create(new CareerFormModel { DriverName = driver, TeamName = team }, new Random(1)));

    [Fact]
    public void AFullTrack_GetsEveryCarOfTheSeries()
    {
        var state = NewCareer();
        var ev = state.Events[0];

        Assert.Equal(CareerSettings.FullGrid, state.Settings.GridLimit);
        Assert.True(CareerEngine.BuildGrid(state, ev, 60).Count > 40);
    }

    [Theory]
    [InlineData(24, CareerSettings.FullGrid)]
    [InlineData(30, 30)]
    public void AnOldGridSetting_IsCarriedOver_UnlessItWasTheDefault(int saved, int expected)
    {
        var settings = new CareerSettings { MaxCars = saved };

        settings.CarryOver();

        Assert.Equal(expected, settings.GridLimit);
        Assert.Null(settings.MaxCars);
    }

    [Fact]
    public void OwnTeams_AreTheOnlyRivals()
    {
        ClassTagModel Tag(string name) => new() { ItemName = name };
        DriverModel Driver(string name, string? team, string cls) => new()
        {
            DriverId = Guid.NewGuid(), DriverName = name, TeamName = team, Car = "car_" + name, CarDisplayName = name, Skin = "s", ClassTags = [Tag(cls)]
        };
        var roster = CareerRosterBuilder.Build([Driver("Ann", "Alpha", "GTD"), Driver("Bob", "Beta", "LMGT3"), Driver("Cat", "Gamma", "GTP"), Driver("Dan", null, "GT3")]);

        var state = CareerEngine.Create(new CareerFormModel { DriverName = "Test Player", TeamName = "Test Team", Roster = roster }, new Random(1));

        Assert.Equal(4, roster.Drivers.Count);
        Assert.Equal("car_Ann", roster.Cars["Ann"]);
        Assert.Equal(["Ann", "Bob", "Cat", "Test Player"],
            CareerEngine.BuildGrid(state, state.Events[0], 60).Select(c => c.Driver).Order());
    }

    [Fact]
    public void Qualifying_SavedWithoutTimes_StillGivesTheOrder()
    {
        var state = NewCareer();
        var ev = state.Events[0];
        ev.Qualifying = CareerEngine.BuildGrid(state, ev, 60).Where(c => c.Class == CareerClass.Gt3).OrderBy(c => c.IsPlayer).Select(c => c.Driver).ToList();

        var rows = CareerEngine.QualifyingRows(state, ev);

        Assert.Equal(ev.Qualifying, rows.Select(r => r.Driver));
        Assert.Equal(rows.Count, rows.Single(r => r.IsPlayer).ClassPosition);
    }
}
