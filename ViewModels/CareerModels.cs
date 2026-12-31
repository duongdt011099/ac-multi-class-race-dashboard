using System.Text.Json.Serialization;
using MulticlassRace.Models;
using MulticlassRace.Services.Career;

namespace MulticlassRace.ViewModels;

/// <summary>Everything a career remembers. Changed only by <c>CareerEngine</c>.</summary>
public class CareerState
{
    /// <summary>The id of the saved career; kept beside the document, not in it.</summary>
    [JsonIgnore]
    public Guid Id { get; set; }

    public int Version { get; set; } = 1;

    public string DriverName { get; set; } = string.Empty;

    public string? Nationality { get; set; }

    /// <summary>The player's own 3D figure; null in a career from before it could be designed.</summary>
    public CareerLook? Look { get; set; }

    public string TeamName { get; set; } = string.Empty;

    public CareerLogo Logo { get; set; } = new();

    public CareerClass Class { get; set; } = CareerClass.Gt3;

    /// <summary>The series raced next to IMSA in LMP2 (the WEC has no LMP2 class): elms or alms.</summary>
    public string Lmp2Series { get; set; } = "elms";

    public int Year { get; set; }

    public DateOnly Today { get; set; }

    public long Money { get; set; }

    /// <summary>The player's driver rating (0-99), earned in races.</summary>
    public double Rating { get; set; }

    /// <summary>How cleanly the player drives (0-99). Grows with clean laps, drops with contacts and track cuts.</summary>
    public double SafetyRating { get; set; } = 60;

    public int Reputation { get; set; }

    public CareerSettings Settings { get; set; } = new();

    /// <summary>Real car model key to the installed car (folder id) that stands in for it.</summary>
    public Dictionary<string, string> Cars { get; set; } = new();

    /// <summary>Rival teams' cars the user gave a car or skin of their own, by <c>CareerEngine.LiveryKey</c>.</summary>
    public Dictionary<string, CareerLivery> Liveries { get; set; } = new();

    /// <summary>Real circuit name to the installed track.</summary>
    public Dictionary<string, CareerTrack> Tracks { get; set; } = new();

    /// <summary>The user's own teams and drivers as they were when the career began; null races against the real ones.</summary>
    public CareerRoster? Roster { get; set; }

    /// <summary>The model the team races, a key of <see cref="Cars"/>: a real one, or any other installed car.</summary>
    public string TeamModel { get; set; } = string.Empty;

    /// <summary>Name of the team's car when it is not one of the real models.</summary>
    public string? TeamCarName { get; set; }

    /// <summary>The one skin of all cars in a career from before each had its own; moved to the cars when it is read.</summary>
    public string? TeamSkin { get; set; }

    /// <summary>Index 0 is the player's car; car n belongs to teammate n - 1.</summary>
    public List<CareerCar> Garage { get; set; } = new();

    /// <summary>Level per facility; one that is missing has not been built.</summary>
    public Dictionary<CareerFacility, int> Facilities { get; set; } = new();

    /// <summary>Facilities under construction.</summary>
    public List<CareerProject> Projects { get; set; } = new();

    /// <summary>Parts for the player's car that are on their way or being built, one per part at most.</summary>
    public List<CareerPartOrder> Orders { get; set; } = new();

    /// <summary>Parts of the player's car the crew repairs by itself when they are badly worn, as far as the money goes.</summary>
    public HashSet<CarPart> AutoRepairs { get; set; } = new();

    /// <summary>Rating points drivers gained in the training centre, by name.</summary>
    public Dictionary<string, double> Training { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How far the marketing team is towards the next point of reputation, 0-1.</summary>
    public double Publicity { get; set; }

    /// <summary>What happened in the team lately, newest first.</summary>
    public List<CareerNotice> Notices { get; set; } = new();

    public List<CareerTeammate> Teammates { get; set; } = new();

    /// <summary>The player's drivers who race for other teams this season.</summary>
    public List<CareerAwayDriver> Away { get; set; } = new();

    public List<CareerTransferOffer> TransferOffers { get; set; } = new();

    /// <summary>Who drives in the old seat of a hired driver when the car had nobody else, by the hired driver's name.</summary>
    public Dictionary<string, CareerDriver> Replacements { get; set; } = new();

    public List<SponsorDeal> Sponsors { get; set; } = new();

    public List<SponsorDeal> Offers { get; set; } = new();

    public List<CareerEvent> Events { get; set; } = new();

    public List<LedgerLine> Ledger { get; set; } = new();

    /// <summary>Classes a championship top three has opened. Rating and money are checked when joining.</summary>
    public List<CareerClass> EarnedClasses { get; set; } = new();

    public List<CareerSeasonRecord> History { get; set; } = new();

    public bool SeasonOver { get; set; }

    /// <summary>The player has chosen the rounds of this season.</summary>
    public bool CalendarConfirmed { get; set; }

    /// <summary>The rounds are still open to choose: nothing has been raced this season.</summary>
    [JsonIgnore]
    public bool IsReviewingCalendar => !CalendarConfirmed && !SeasonOver
        && Events.All(e => e.Status == CareerEventStatus.Pending && e.Qualifying.Count == 0);

    /// <summary>Contract talks that are open or were broken off lately.</summary>
    public List<CareerTalk> Talks { get; set; } = new();

    public CareerLaunch? Launch { get; set; }

    /// <summary>False for a career from before every car had a crew of three; it is upgraded when it is read.</summary>
    public bool HasCrews { get; set; }

    /// <summary>False for a career whose weather was picked without regard to the time of year; the rounds still to come get a new one.</summary>
    public bool HasSeasonalWeather { get; set; }

    /// <summary>Drivers an upgraded career may still sign without a signing fee.</summary>
    public int FreeSignings { get; set; }

    [JsonIgnore]
    public CareerEvent? NextEvent => NextSession?.Event;

    /// <summary>What is run next: a practice, a qualifying or a race. Weekends of two series can overlap, so it goes by day.</summary>
    [JsonIgnore]
    public CareerSession? NextSession => Events.Where(e => e.Status == CareerEventStatus.Pending)
        .SelectMany(Weekend)
        .Where(s => !s.IsDone)
        .OrderBy(s => s.Date)
        .ThenBy(s => s.Event.Date)
        .FirstOrDefault();

    /// <summary>A session is on today: the calendar waits until it has been run.</summary>
    [JsonIgnore]
    public bool IsRaceWeek => NextSession is { } next && next.Date <= Today;

    /// <summary>
    /// The sessions of an event, one per day. Practice and qualifying are there while they are switched on; after the
    /// race only if they were run.
    /// </summary>
    public IEnumerable<CareerSession> Weekend(CareerEvent ev)
    {
        var pending = ev.Status == CareerEventStatus.Pending;

        if (Settings.Practice && ev.PracticeDate is { } practice && (pending || ev.PracticeResults.Count > 0))
        {
            yield return new CareerSession(ev, SessionType.Practice, practice);
        }

        if (ev.Qualifying.Count > 0 || (pending && Settings.Qualifying))
        {
            yield return new CareerSession(ev, SessionType.Qualifying, ev.QualifyingDate);
        }

        yield return new CareerSession(ev, SessionType.Race, ev.Date);
    }
}

/// <summary>One day of a race weekend.</summary>
public sealed record CareerSession(CareerEvent Event, SessionType Type, DateOnly Date)
{
    public bool IsDone => Event.Status != CareerEventStatus.Pending || Type switch
    {
        // Once the grid is decided there is nothing left to practise for.
        SessionType.Practice => Event.PracticeDone || Event.Qualifying.Count > 0,
        SessionType.Qualifying => Event.Qualifying.Count > 0,
        _ => false
    };
}

public class CareerSettings
{
    public CareerCurrency Currency { get; set; }

    /// <summary>Race length as a percentage of the real race.</summary>
    public int LengthPercent { get; set; } = 10;

    /// <summary>The grid limit that stands for "every car the series and the track have room for".</summary>
    public const int FullGrid = 60;

    public int GridLimit { get; set; } = FullGrid;

    /// <summary>
    /// The limit as careers saved it before <see cref="GridLimit"/>. Its default of 24 cut the field short, so only a
    /// number the player chose is carried over.
    /// </summary>
    public int? MaxCars { get; set; }

    public void CarryOver()
    {
        if (MaxCars is { } chosen and not 24)
        {
            GridLimit = Math.Clamp(chosen, 10, FullGrid);
        }

        MaxCars = null;
    }

    /// <summary>AI strength of a 99-rated driver; everyone else is below it.</summary>
    public int AiLevel { get; set; } = 98;

    public int AiAggression { get; set; } = 50;

    /// <summary>Off in a career from before practice existed; a new one starts with it.</summary>
    public bool Practice { get; set; }

    public int PracticeMinutes { get; set; } = 20;

    public bool Qualifying { get; set; } = true;

    public int QualifyingMinutes { get; set; } = 10;

    public bool SafetyCar { get; set; } = true;
}

public class CareerTrack
{
    public string TrackName { get; set; } = string.Empty;

    public string? Layout { get; set; }
}

public class CareerCar
{
    /// <summary>Skin of this car; null races in the first one of the model.</summary>
    public string? Skin { get; set; }

    /// <summary>Wear per part, 0 (new) to 100 (broken).</summary>
    public Dictionary<CarPart, double> Wear { get; set; } = Enum.GetValues<CarPart>().ToDictionary(p => p, _ => 0d);

    /// <summary>How far the workshop has developed each part; one that is missing is a supplier's standard part (0).</summary>
    public Dictionary<CarPart, int> Levels { get; set; } = new();

    public EngineSpec EngineSpec { get; set; } = EngineSpec.Standard;

    public EngineMode EngineMode { get; set; } = EngineMode.Normal;

    [JsonIgnore]
    public IEnumerable<CarPart> BrokenParts => Wear.Where(w => w.Value >= 100).Select(w => w.Key);

    [JsonIgnore]
    public bool CanRace => Wear.Values.All(w => w < 100);
}

/// <summary>A part that was paid for and is not in the car yet.</summary>
public class CareerPartOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public CarPart Part { get; set; }

    public EngineSpec Spec { get; set; }

    public int Level { get; set; }

    public PartSource Source { get; set; }

    public long Price { get; set; }

    public DateOnly Ordered { get; set; }

    /// <summary>The day it leaves the supplier's warehouse.</summary>
    public DateOnly Ships { get; set; }

    /// <summary>The day it is fitted to the car.</summary>
    public DateOnly Arrives { get; set; }

    public PartStage Stage(DateOnly today) => Source == PartSource.Workshop ? PartStage.Building : today < Ships ? PartStage.Packing : PartStage.Shipping;

    /// <summary>0-1.</summary>
    public double Progress(DateOnly today) => CareerProject.Share(Ordered, Arrives, today);
}

/// <summary>A facility that is being built or enlarged.</summary>
public class CareerProject
{
    public CareerFacility Facility { get; set; }

    /// <summary>The level it has when it is ready.</summary>
    public int Level { get; set; }

    public DateOnly Started { get; set; }

    public DateOnly Ready { get; set; }

    /// <summary>0-1.</summary>
    public double Progress(DateOnly today) => Share(Started, Ready, today);

    internal static double Share(DateOnly from, DateOnly to, DateOnly today)
        => Math.Clamp((today.DayNumber - from.DayNumber) / (double)Math.Max(1, to.DayNumber - from.DayNumber), 0, 1);
}

public class CareerNotice
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DateOnly Date { get; set; }

    public CareerNoticeKind Kind { get; set; }

    public CarPart? Part { get; set; }

    public CareerFacility? Facility { get; set; }

    public string? Driver { get; set; }

    /// <summary>The new level or rating, or for a worn or repaired part the condition it has now.</summary>
    public int Level { get; set; }

    /// <summary>The condition of a part before it was replaced or repaired.</summary>
    public int? Before { get; set; }

    /// <summary>What a repair cost.</summary>
    public long Price { get; set; }
}

public class CareerTeammate
{
    public string Name { get; set; } = string.Empty;

    public long Salary { get; set; }

    /// <summary>The car in the garage they share: 0 is the player's. Null until they have one.</summary>
    public int? Car { get; set; }

    /// <summary>Seasons on the contract, the current one included.</summary>
    public int SeasonsLeft { get; set; } = 1;

    /// <summary>Has a contract for the next season, too. Only used once a season is over.</summary>
    public bool Extended { get; set; }

    /// <summary>The team this driver is borrowed from; null for the team's own drivers.</summary>
    public string? LoanFrom { get; set; }

    /// <summary>Races until a borrowed driver goes back.</summary>
    public int LoanRaces { get; set; }
}

/// <summary>A driver of the player who races for another team: lent for some races, or sold for the season.</summary>
public class CareerAwayDriver
{
    public string Name { get; set; } = string.Empty;

    public string Team { get; set; } = string.Empty;

    /// <summary>Null when sold.</summary>
    public int? RacesLeft { get; set; }

    /// <summary>What the driver returns to; null when sold.</summary>
    public CareerTeammate? Contract { get; set; }
}

/// <summary>Another team wants one of the player's drivers.</summary>
public class CareerTransferOffer
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Driver { get; set; } = string.Empty;

    public string Team { get; set; } = string.Empty;

    /// <summary>Length of a loan; null when the team wants to buy the driver.</summary>
    public int? Races { get; set; }

    public long Fee { get; set; }

    public DateOnly Expires { get; set; }

    /// <summary>How often the player may still ask for more; 0 once a price is agreed.</summary>
    public int AsksLeft { get; set; } = CareerRules.BidAsks;

    /// <summary>The most the team pays, which the player never sees. Set when the player first asks for more.</summary>
    public long? Limit { get; set; }
}

public enum CareerBidReply
{
    /// <summary>The offer now stands at the price the player asked for.</summary>
    Agreed,

    /// <summary>The team raised its offer, but not that far.</summary>
    Raised,

    /// <summary>The team took its offer back.</summary>
    Withdrawn
}

/// <summary>A loan that ended after a race. The driver came back to the player, or went home to the other team.</summary>
public sealed record CareerLoanEnd(string Driver, string Team, bool ToPlayer);

/// <summary>A rival car that changes drivers because one of them joins or leaves the player's team.</summary>
public sealed record CareerSeatChange(string Team, string Driver);

public class CareerTalk
{
    public string Driver { get; set; } = string.Empty;

    public DateOnly Started { get; set; }

    public int OffersLeft { get; set; }

    /// <summary>What the driver asks now, as a share of the full price.</summary>
    public double Ask { get; set; } = 1;
}

public enum CareerOfferReply
{
    Accepted,
    Countered,
    Insulted,
    LeftTheTable
}

/// <summary>What a driver wants from a team before talking about money.</summary>
public sealed record CareerDemands(long Cash, long CashNeeded, int Reputation, int ReputationNeeded, int Condition, int ConditionNeeded)
{
    public bool CashMet => Cash >= CashNeeded;

    public bool ReputationMet => Reputation >= ReputationNeeded;

    public bool ConditionMet => Condition >= ConditionNeeded;

    public bool Met => CashMet && ReputationMet && ConditionMet;
}

public class SponsorDeal
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public SponsorSlot Slot { get; set; }

    public long SigningBonus { get; set; }

    public long Weekly { get; set; }

    public SponsorGoal Goal { get; set; }

    public int GoalCount { get; set; }

    public int GoalProgress { get; set; }

    public long GoalBonus { get; set; }

    [JsonIgnore]
    public bool GoalReached => GoalProgress >= GoalCount;
}

public class LedgerLine
{
    public DateOnly Date { get; set; }

    public LedgerKind Kind { get; set; }

    public long Amount { get; set; }

    public string? Detail { get; set; }
}

public class CareerEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Series { get; set; } = string.Empty;

    public int Round { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Circuit { get; set; } = string.Empty;

    public string Country { get; set; } = string.Empty;

    /// <summary>The day of the race.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Null when the event has no practice of its own: the second race of a double weekend.</summary>
    public DateOnly? PracticeDate { get; set; }

    public DateOnly QualifyingDate { get; set; }

    /// <summary>Length of the real race; the race that is driven is a percentage of it.</summary>
    public int RealMinutes { get; set; }

    public List<CareerClass> Classes { get; set; } = new();

    public string Weather { get; set; } = SessionConditionOptions.DefaultWeather;

    public double SunAngle { get; set; } = SessionConditionOptions.DefaultSunAngle;

    public CareerEventStatus Status { get; set; }

    /// <summary>Left out while the calendar is being reviewed; confirming it takes these rounds off.</summary>
    public bool Skipped { get; set; }

    /// <summary>Practice was driven or skipped.</summary>
    public bool PracticeDone { get; set; }

    /// <summary>Best laps of a practice the player drove; empty when it was skipped.</summary>
    public List<CareerResultRow> PracticeResults { get; set; } = new();

    /// <summary>Drivers in qualifying order; empty until qualifying has been run.</summary>
    public List<string> Qualifying { get; set; } = new();

    /// <summary>The same with times. Missing for a qualifying from before times were kept.</summary>
    public List<CareerResultRow> QualifyingResults { get; set; } = new();

    public List<CareerResultRow> Results { get; set; } = new();

    public CareerRaceReport? Report { get; set; }
}

public class CareerResultRow
{
    /// <summary>The driver who stands for the car: results of the game are matched by this name.</summary>
    public string Driver { get; set; } = string.Empty;

    /// <summary>Everyone who shares the car, <see cref="Driver"/> first. Empty when they drove alone.</summary>
    public List<string> Crew { get; set; } = new();

    [JsonIgnore]
    public IReadOnlyList<string> Drivers => Crew.Count > 0 ? Crew : [Driver];

    public string Team { get; set; } = string.Empty;

    public CareerClass Class { get; set; }

    public int Position { get; set; }

    public int ClassPosition { get; set; }

    public int Points { get; set; }

    public int Laps { get; set; }

    public int BestLapMs { get; set; }

    /// <summary>Time added after the race because a driver stayed in the car too long.</summary>
    public int PenaltySeconds { get; set; }

    /// <summary>Reached the highest penalty: last in class, without points.</summary>
    public bool Disqualified { get; set; }

    /// <summary>The place in class that can earn something. A disqualified car has none, however small its class is.</summary>
    [JsonIgnore]
    public int? Place => Disqualified ? null : ClassPosition;

    public bool IsPlayer { get; set; }

    /// <summary>The player or a teammate.</summary>
    public bool IsTeam { get; set; }
}

/// <summary>What a race meant for the team, shown with its result.</summary>
public class CareerRaceReport
{
    public bool Simulated { get; set; }

    public long Prize { get; set; }

    public long SponsorBonus { get; set; }

    public long Costs { get; set; }

    public double RatingChange { get; set; }

    public double SafetyChange { get; set; }

    /// <summary>Null when the race was simulated or its file has no incidents (an older in-game app).</summary>
    public CareerIncidents? Incidents { get; set; }

    public List<CareerBrokenPart> Broken { get; set; } = new();

    /// <summary>Parts that were worn after the race and had no replacement on the way.</summary>
    public List<CareerWornPart> Worn { get; set; } = new();

    /// <summary>What the crew repaired by itself after the race.</summary>
    public List<CareerRepair> Repaired { get; set; } = new();

    /// <summary>Teammates who left because the team could not pay their salary.</summary>
    public List<string> LeftUnpaid { get; set; } = new();

    public List<CareerLoanEnd> LoansEnded { get; set; } = new();
}

/// <summary>What the in-game app counted against the player in a race.</summary>
public sealed record CareerIncidents(int Contacts, int Walls, int Cuts)
{
    [JsonIgnore]
    public int Points => Contacts * 4 + Walls * 2 + Cuts;
}

public sealed record CareerBrokenPart(int Car, CarPart Part);

public sealed record CareerWornPart(CarPart Part, double Wear);

public sealed record CareerRepair(CarPart Part, long Price);

public class CareerSeasonRecord
{
    public int Year { get; set; }

    public CareerClass Class { get; set; }

    public string Series { get; set; } = string.Empty;

    public int Position { get; set; }

    public int Points { get; set; }

    public int Wins { get; set; }

    /// <summary>For the player's place in the drivers' championship.</summary>
    public long Bonus { get; set; }

    /// <summary>Null in seasons that ended before teams were paid for their place.</summary>
    public int? TeamPosition { get; set; }

    public int TeamCount { get; set; }

    public long TeamPrize { get; set; }
}

/// <summary>What the team's place in a championship pays at the end of the season.</summary>
public sealed record CareerTeamPrize(string Series, int Position, int Teams, long Amount);

/// <summary>The session last handed to the game, so its result can be read against the cars that raced.</summary>
public class CareerLaunch
{
    public Guid EventId { get; set; }

    public bool Completed { get; set; }

    public QuickRaceLaunchSnapshot Snapshot { get; set; } = new();

    /// <summary>The crew of each car as launched, by the driver who stands for it.</summary>
    public Dictionary<string, List<string>> Crews { get; set; } = new();
}

/// <summary>What the player enters to start a career.</summary>
/// <summary>What one rival car looks like in the game. Whatever is null is chosen automatically.</summary>
public sealed class CareerLivery
{
    /// <summary>Installed car (folder id).</summary>
    public string? Car { get; set; }

    public string? CarName { get; set; }

    public string? Skin { get; set; }
}

/// <summary>The face and hair of a driver's 3D figure; the choices are in <c>CareerLooks</c>.</summary>
public sealed class CareerLook
{
    public string Face { get; set; } = "european";

    public bool Female { get; set; }

    public string Hair { get; set; } = "short02";

    public string HairColor { get; set; } = "#4a2f1c";

    public bool Stubble { get; set; } = true;

    public CareerLook Copy() => (CareerLook)MemberwiseClone();
}

public class CareerFormModel
{
    public string DriverName { get; set; } = string.Empty;

    public string? Nationality { get; set; }

    public CareerLook Look { get; set; } = new();

    public string TeamName { get; set; } = string.Empty;

    public CareerLogo Logo { get; set; } = new();

    /// <summary>The rivals, when they come from the main menu's Teams and Drivers; null uses the real ones.</summary>
    public CareerRoster? Roster { get; set; }

    /// <summary>The class to start in. The driver is an amateur in all of them.</summary>
    public CareerClass Class { get; set; } = CareerClass.Gt3;

    /// <summary>The series raced next to IMSA when starting in LMP2.</summary>
    public string Lmp2Series { get; set; } = "elms";

    /// <summary>The installed car to start with, of any kind; null takes the first model of the class.</summary>
    public string? TeamCar { get; set; }

    public string? TeamCarName { get; set; }

    /// <summary>The first title sponsor, a key of <c>CareerRules.Backers</c>. Decides the starting budget.</summary>
    public string? Backer { get; set; }

    /// <summary>The first drivers, on the contracts that were negotiated.</summary>
    public List<CareerSigning> Signings { get; set; } = new();

    public CareerSettings Settings { get; set; } = new() { Practice = true };
}

/// <summary>
/// Teams and drivers copied from the main menu. Every driver of a team with a known class has a car on the grid of
/// each series; the others can only be hired.
/// </summary>
public sealed class CareerRoster
{
    public List<CareerDriver> Drivers { get; set; } = new();

    public List<CareerEntry> Entries { get; set; } = new();

    /// <summary>Made-up drivers who complete the crews of the user's cars, and a few without a team.</summary>
    public List<CareerDriver> CoDrivers { get; set; } = new();

    /// <summary>Installed car (folder id) of a driver, for those who have one.</summary>
    public Dictionary<string, string> Cars { get; set; } = new();

    /// <summary>Skin of a driver.</summary>
    public Dictionary<string, string> Skins { get; set; } = new();

    /// <summary>Display name of the cars in <see cref="Cars"/>.</summary>
    public Dictionary<string, string> CarNames { get; set; } = new();

    public int CountOf(CareerClass cls) => Entries.Count(e => e.Class == cls);

    public CareerDriver? Find(string name) => Drivers.Concat(CoDrivers).FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool HasTeam(string name) => Entries.Any(e => string.Equals(e.Team, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A car on a career grid. The driver who stands for it, and their rating, decide its AI strength.</summary>
public sealed record CareerGridCar(
    string Driver,
    string? Nationality,
    string Team,
    CareerClass Class,
    string Model,
    double Rating,
    int? GarageIndex)
{
    public bool IsPlayer => GarageIndex == 0;

    public bool IsTeam => GarageIndex is not null;

    /// <summary>Everyone who shares the car, <see cref="Driver"/> first.</summary>
    public IReadOnlyList<string> Crew { get; init; } = [Driver];

    /// <summary>Key of a rival in <see cref="CareerState.Liveries"/>.</summary>
    public string? LiveryKey { get; init; }

    /// <summary>The average rating of the crew: it decides a simulated race.</summary>
    public double Pace { get; init; } = Rating;
}

/// <summary>A rival car of this season, for the setup.</summary>
public sealed record CareerRival(string Key, CareerClass Class, string Number, string Team, string Model, IReadOnlyList<string> Crew);

/// <summary>A driver the player signs in the setup of a career.</summary>
public sealed record CareerSigning(CareerTeammate Contract, long Fee);

/// <summary>Drivers who shared every race have the same position.</summary>
public sealed record CareerStanding(int Position, string Name, string Team, int Points, int Wins, bool IsPlayer, bool IsTeam);

/// <summary>What it takes to join a class, and what the team has.</summary>
public sealed record CareerPromotion(CareerClass Class, bool ResultEarned, int RatingNeeded, bool RatingReached, long Fee, bool CanPay)
{
    public bool Ready => ResultEarned && RatingReached && CanPay;
}
