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

    /// <summary>Real circuit name to the installed track.</summary>
    public Dictionary<string, CareerTrack> Tracks { get; set; } = new();

    /// <summary>The user's own teams and drivers as they were when the career began; null races against the real ones.</summary>
    public CareerRoster? Roster { get; set; }

    /// <summary>The model the team races, a key of <see cref="Cars"/>: a real one, or any other installed car.</summary>
    public string TeamModel { get; set; } = string.Empty;

    /// <summary>Name of the team's car when it is not one of the real models.</summary>
    public string? TeamCarName { get; set; }

    public string? TeamSkin { get; set; }

    /// <summary>Index 0 is the player's car; car n belongs to teammate n - 1.</summary>
    public List<CareerCar> Garage { get; set; } = new();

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

    [JsonIgnore]
    public CareerEvent? NextEvent => Events.FirstOrDefault(e => e.Status == CareerEventStatus.Pending);

    /// <summary>The next race is this weekend: the calendar waits until it has been run.</summary>
    [JsonIgnore]
    public bool IsRaceWeek => NextEvent is { } next && next.Date <= Today;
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
    /// <summary>Wear per part, 0 (new) to 100 (broken).</summary>
    public Dictionary<CarPart, double> Wear { get; set; } = Enum.GetValues<CarPart>().ToDictionary(p => p, _ => 0d);

    public EngineSpec EngineSpec { get; set; } = EngineSpec.Standard;

    public EngineMode EngineMode { get; set; } = EngineMode.Normal;

    [JsonIgnore]
    public IEnumerable<CarPart> BrokenParts => Wear.Where(w => w.Value >= 100).Select(w => w.Key);

    [JsonIgnore]
    public bool CanRace => Wear.Values.All(w => w < 100);
}

public class CareerTeammate
{
    public string Name { get; set; } = string.Empty;

    public long Salary { get; set; }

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

    public DateOnly Date { get; set; }

    /// <summary>Length of the real race; the race that is driven is a percentage of it.</summary>
    public int RealMinutes { get; set; }

    public List<CareerClass> Classes { get; set; } = new();

    public string Weather { get; set; } = SessionConditionOptions.DefaultWeather;

    public double SunAngle { get; set; } = SessionConditionOptions.DefaultSunAngle;

    public CareerEventStatus Status { get; set; }

    /// <summary>Left out while the calendar is being reviewed; confirming it takes these rounds off.</summary>
    public bool Skipped { get; set; }

    /// <summary>Drivers in qualifying order; empty until qualifying has been run.</summary>
    public List<string> Qualifying { get; set; } = new();

    /// <summary>The same with times. Missing for a qualifying from before times were kept.</summary>
    public List<CareerResultRow> QualifyingResults { get; set; } = new();

    public List<CareerResultRow> Results { get; set; } = new();

    public CareerRaceReport? Report { get; set; }
}

public class CareerResultRow
{
    public string Driver { get; set; } = string.Empty;

    public string Team { get; set; } = string.Empty;

    public CareerClass Class { get; set; }

    public int Position { get; set; }

    public int ClassPosition { get; set; }

    public int Points { get; set; }

    public int Laps { get; set; }

    public int BestLapMs { get; set; }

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

public class CareerSeasonRecord
{
    public int Year { get; set; }

    public CareerClass Class { get; set; }

    public string Series { get; set; } = string.Empty;

    public int Position { get; set; }

    public int Points { get; set; }

    public int Wins { get; set; }

    public long Bonus { get; set; }
}

/// <summary>The session last handed to the game, so its result can be read against the cars that raced.</summary>
public class CareerLaunch
{
    public Guid EventId { get; set; }

    public bool Completed { get; set; }

    public QuickRaceLaunchSnapshot Snapshot { get; set; } = new();
}

/// <summary>What the player enters to start a career.</summary>
public class CareerFormModel
{
    public string DriverName { get; set; } = string.Empty;

    public string? Nationality { get; set; }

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

    /// <summary>The first teammate, on the contract that was negotiated; null starts without one.</summary>
    public CareerTeammate? Teammate { get; set; }

    public long TeammateFee { get; set; }

    public CareerSettings Settings { get; set; } = new();
}

/// <summary>
/// Teams and drivers copied from the main menu. Every driver of a team with a known class has a car on the grid of
/// each series; the others can only be hired.
/// </summary>
public sealed class CareerRoster
{
    public List<CareerDriver> Drivers { get; set; } = new();

    public List<CareerEntry> Entries { get; set; } = new();

    /// <summary>Installed car (folder id) of a driver, for those who have one.</summary>
    public Dictionary<string, string> Cars { get; set; } = new();

    /// <summary>Skin of a driver.</summary>
    public Dictionary<string, string> Skins { get; set; } = new();

    /// <summary>Display name of the cars in <see cref="Cars"/>.</summary>
    public Dictionary<string, string> CarNames { get; set; } = new();

    public int CountOf(CareerClass cls) => Entries.Count(e => e.Class == cls);

    public CareerDriver? Find(string name) => Drivers.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool HasTeam(string name) => Entries.Any(e => string.Equals(e.Team, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A car on a career grid. Rating decides its AI strength and its simulated pace.</summary>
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
}

public sealed record CareerStanding(int Position, string Name, string Team, int Points, int Wins, bool IsPlayer, bool IsTeam);

/// <summary>What it takes to join a class, and what the team has.</summary>
public sealed record CareerPromotion(CareerClass Class, bool ResultEarned, int RatingNeeded, bool RatingReached, long Fee, bool CanPay)
{
    public bool Ready => ResultEarned && RatingReached && CanPay;
}
