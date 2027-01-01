using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>A title sponsor that backs a new team.</summary>
public sealed record CareerBacker(string Name, long Budget, long Weekly, SponsorGoal Goal, int GoalCount, long GoalBonus);

/// <summary>The numbers of career mode: prices, points, wear, ratings. Balance changes belong here.</summary>
public static class CareerRules
{
    /// <summary>The first title sponsors to choose from: more money now, or more every week.</summary>
    public static readonly CareerBacker[] Backers =
    [
        new("Redwood Capital", 2_000_000, 8_000, SponsorGoal.Podiums, 5, 150_000),
        new("Apexline", 1_500_000, 18_000, SponsorGoal.TopTens, 10, 120_000),
        new("Borealis Oil", 1_000_000, 28_000, SponsorGoal.TopTens, 12, 150_000),
        new("Volta Racing Fuel", 1_250_000, 14_000, SponsorGoal.Wins, 3, 900_000)
    ];

    /// <summary>The same sponsors for a team that starts in a higher class, where everything costs more.</summary>
    public static IReadOnlyList<CareerBacker> BackersFor(CareerClass cls) => Backers
        .Select(b => b with
        {
            Budget = Round(b.Budget * Scale(cls)),
            Weekly = Round(b.Weekly * Scale(cls)),
            GoalBonus = Round(b.GoalBonus * Scale(cls))
        })
        .ToList();

    /// <summary>Every career starts as an amateur, whatever the class.</summary>
    public const double StartingRating = 60;

    /// <summary>Where Silver and Gold begin; the same steps open LMP2 and Hypercar.</summary>
    public const int SilverFrom = 70;

    public const int GoldFrom = 82;

    public const int StartingReputation = 10;

    /// <summary>A new career needs the teams and drivers set up first. Their cars do not matter: a career chooses its own.</summary>
    public static bool IsLocked(IEnumerable<ViewModels.DriverModel> drivers, int savedCareers)
        => savedCareers == 0 && !drivers.Any();

    /// <summary>The player's car and one teammate's: what a new team, or a team that moves up, owns.</summary>
    public const int StartingCars = 2;

    public const int MaxCars = 3;

    /// <summary>Drivers who share a car, as in the real endurance series.</summary>
    public const int CrewSize = 3;

    /// <summary>Pay and fees now that a team of two cars has five drivers to pay instead of one: about a third of before.</summary>
    public const double CrewPay = 0.34;

    /// <summary>Every driver contract ends with its season, unless it is extended then.</summary>
    public const int MaxContractSeasons = 1;

    /// <summary>A championship finish at least this good earns the next class.</summary>
    public const int PromotionPosition = 3;

    /// <summary>What a repair costs of a new part's price, and the wear it leaves: a way back for a team short of money.</summary>
    public const double RepairShare = 0.4;

    public const double RepairedWear = 50;

    /// <summary>
    /// Wear from which the crew repairs a part by itself: enough for a repair to be worth its price, and early enough
    /// that the part gets through the next race before it may fail.
    /// </summary>
    public const double AutoRepairFrom = 55;

    /// <summary>Share of the class winner's laps a car needs to be classified for points.</summary>
    public const double ClassifiedShare = 0.7;

    /// <summary>Offers a driver listens to before leaving the table, and the days until they talk again.</summary>
    public const int TalkOffers = 3;

    public const int TalkPauseDays = 28;

    /// <summary>Restrictor of a car with new standard parts, so better parts have room to be faster.</summary>
    public const int BaseRestrictor = 5;

    /// <summary>Below this wear a part has lost nothing; above it, performance fades and it may fail.</summary>
    public const double WornFrom = 40;

    public const double FailureFrom = 70;

    private static readonly int[] StandardPoints = [25, 18, 15, 12, 10, 8, 6, 4, 2, 1];
    private static readonly int[] LongPoints = [38, 27, 23, 18, 15, 12, 9, 6, 3, 2];
    private static readonly int[] DayPoints = [50, 36, 30, 24, 20, 16, 12, 8, 4, 2];

    /// <summary>1.0 for GT3; costs and income grow with the class.</summary>
    public static double Scale(CareerClass cls) => cls switch
    {
        CareerClass.Hypercar => 4.5,
        CareerClass.Lmp2 => 1.8,
        _ => 1
    };

    public static CareerClass? NextClass(CareerClass cls) => cls switch
    {
        CareerClass.Gt3 => CareerClass.Lmp2,
        CareerClass.Lmp2 => CareerClass.Hypercar,
        _ => null
    };

    public static int RatingNeeded(CareerClass cls) => cls switch
    {
        CareerClass.Hypercar => GoldFrom,
        CareerClass.Lmp2 => SilverFrom,
        _ => 0
    };

    public static RatingTier Tier(double rating) => rating switch
    {
        >= GoldFrom => RatingTier.Gold,
        >= SilverFrom => RatingTier.Silver,
        _ => RatingTier.Bronze
    };

    /// <summary>Sponsors a team can have at once: better drivers attract more of them.</summary>
    public static int SponsorPlaces(RatingTier tier) => tier switch
    {
        RatingTier.Gold => 4,
        RatingTier.Silver => 2,
        _ => 1
    };

    /// <summary>The driver level that opens a sponsor place.</summary>
    public static RatingTier TierFor(SponsorSlot slot) => Enum.GetValues<RatingTier>().Order().First(t => (int)slot < SponsorPlaces(t));

    /// <summary>How far the rating is through its rank, 0-1.</summary>
    public static double TierProgress(double rating)
    {
        var (from, to) = Tier(rating) switch
        {
            RatingTier.Gold => (GoldFrom, 99),
            RatingTier.Silver => (SilverFrom, GoldFrom),
            _ => (40, SilverFrom)
        };

        return Math.Clamp((rating - from) / (to - from), 0, 1);
    }

    /// <summary>
    /// Safety earned by a race: incident points per lap decide it, so a contact in a long race costs less than in
    /// a sprint. A clean race always gains, and like the driver rating it gets harder near the top.
    /// </summary>
    public static double SafetyChange(double rating, CareerIncidents incidents, int laps)
    {
        var change = Math.Clamp(2 - incidents.Points / (double)Math.Max(laps, 8) * 6, -4, 2);

        return change > 0 ? change * Math.Clamp((100 - rating) / 40, 0.2, 1) : change;
    }

    /// <summary>Entry fee and two new cars.</summary>
    public static long PromotionFee(CareerClass cls) => cls switch
    {
        CareerClass.Hypercar => 8_000_000,
        CareerClass.Lmp2 => 3_000_000,
        _ => 0
    };

    public static long CarPrice(CareerClass cls) => Round(450_000 * Scale(cls));

    public static long EntryCost(CareerClass cls) => Round(20_000 * Scale(cls));

    /// <summary>Prize for one car, by class position.</summary>
    public static long Prize(CareerClass cls, int classPosition, int realMinutes)
    {
        int[] table = [250, 180, 140, 110, 90, 75, 62, 52, 44, 38];
        var amount = classPosition <= table.Length ? table[classPosition - 1] : 30;

        // The classics pay more.
        var length = realMinutes >= 24 * 60 ? 2.0 : realMinutes >= 8 * 60 ? 1.4 : 1.0;

        return Round(amount * 1000 * Scale(cls) * length);
    }

    public static long ChampionshipBonus(CareerClass cls, int position) => position switch
    {
        1 => Round(1_000_000 * Scale(cls)),
        2 => Round(600_000 * Scale(cls)),
        3 => Round(400_000 * Scale(cls)),
        <= 10 => Round(150_000 * Scale(cls)),
        _ => 0
    };

    /// <summary>
    /// Paid to every team at the end of a season: the last one can afford about another season, the best ones can grow.
    /// Races sat out are not paid.
    /// </summary>
    public static long TeamPrize(CareerClass cls, int position, int teams, double raced)
    {
        var beaten = teams <= 1 ? 1 : Math.Clamp((teams - position) / (double)(teams - 1), 0, 1);

        // What a season at the back loses does not grow like the prices do, because the higher classes earn more on the way.
        var (last, extra) = cls switch
        {
            CareerClass.Hypercar => (700_000, 1_500_000),
            CareerClass.Lmp2 => (400_000, 700_000),
            _ => (500_000, 600_000)
        };

        return Round((last + extra * beaten * beaten) * Math.Clamp(raced, 0, 1));
    }

    /// <summary>Pay per race. Grows steeply: a star costs many times a solid professional.</summary>
    public static long Salary(int rating) => RoundPay(8_000 * CrewPay * Math.Exp((Math.Max(rating, 60) - 60) * 0.093));

    /// <summary>Paid once when signing. A longer contract costs more now and nothing at each renewal.</summary>
    public static long SigningFee(int rating, int seasons) => RoundPay(Salary(rating) * (2.5 + 1.5 * seasons));

    /// <summary>A driver who stays asks for half of what a new one costs.</summary>
    public static long RenewalFee(int rating) => RoundPay(SigningFee(rating, 1) * 0.5);

    /// <summary>Paid to the team that lends a driver, on top of the salary. A few races cost less than a contract.</summary>
    public static long LoanFee(int rating, int races) => RoundPay(Salary(rating) * 0.6 * races);

    public const int MaxLoanRaces = 5;

    /// <summary>The chance per driver and week that another team asks for them.</summary>
    public const double OfferChance = 0.03;

    public const double LateOfferChance = 0.07;

    /// <summary>The chance per driver at the start of a season.</summary>
    public const double NewYearOfferChance = 0.14;

    public const int OfferDays = 14;

    /// <summary>How often a team lets the player ask for more before it loses interest.</summary>
    public const int BidAsks = 3;

    /// <summary>Asking for more than this share of what a team can pay ends the talks at once.</summary>
    public const double BidWalkAway = 1.3;

    /// <summary>The most a team pays: up to 60% above the driver's value, and always a little more than it offered.</summary>
    public static long BidLimit(long offered, long value, double luck) => RoundPay(Math.Max(offered * 1.05, value * (1 + 0.6 * luck)));

    /// <summary>Reputation a driver wants before talking: anyone joins at 78, the very best want a known team.</summary>
    public static int ReputationNeeded(int rating) => Math.Clamp((rating - 78) * 3, 0, 60);

    /// <summary>Condition of the team's car (100 is new) a driver wants to see.</summary>
    public static int ConditionNeeded(int rating) => rating >= 90 ? 60 : rating >= 82 ? 40 : 0;

    public static int Condition(CareerCar car) => (int)Math.Round(100 - car.Wear.Values.DefaultIfEmpty(0).Average());

    /// <summary>
    /// The lowest share of the asking price a driver accepts, 0.80-0.95. Always the same for a driver, so leaving
    /// and coming back does not roll the dice again.
    /// </summary>
    public static double Reserve(string driver) => 0.80 + Seed(driver) % 16 / 100.0;

    /// <summary>A number that stays the same for a name on every start of the app.</summary>
    public static uint Seed(string name) => name.Aggregate(2166136261u, (hash, c) => (hash ^ c) * 16777619u);

    /// <summary>A part the workshop has developed further costs a quarter more per level.</summary>
    public static long PartPrice(CareerClass cls, CarPart part, EngineSpec spec = EngineSpec.Standard, int level = 0)
    {
        var price = part switch
        {
            CarPart.Engine => 120_000 * spec switch
            {
                EngineSpec.Performance => 1.5,
                EngineSpec.Endurance => 1.15,
                _ => 1
            },
            CarPart.Gearbox => 60_000,
            CarPart.Suspension => 35_000,
            CarPart.Brakes => 25_000,
            _ => 20_000
        };

        return Round(price * (1 + 0.25 * level) * Scale(cls));
    }

    // ---------- Waiting for parts and buildings ----------

    /// <summary>Days from the order to the car. The more a part matters, the longer it takes; logistics saves a tenth per level.</summary>
    public static int ShippingDays(CarPart part, int logistics)
    {
        var days = part switch
        {
            CarPart.Engine => 12,
            CarPart.Gearbox => 9,
            CarPart.Suspension => 6,
            CarPart.Brakes => 5,
            _ => 4
        };

        return Math.Max(2, (int)Math.Ceiling(days * (1 - 0.1 * logistics)));
    }

    /// <summary>The share of the shipping days a part is still in the warehouse.</summary>
    public static int PackingDays(int shippingDays) => Math.Max(1, shippingDays / 3);

    /// <summary>Days the engineers need. A higher part takes longer, a workshop that is ahead of it is quicker.</summary>
    public static int BuildDays(CarPart part, int level, int workshop)
    {
        var days = part switch
        {
            CarPart.Engine => 16,
            CarPart.Gearbox => 12,
            CarPart.Suspension => 9,
            CarPart.Brakes => 7,
            _ => 6
        };

        return Math.Max(3, (int)Math.Ceiling(days * (1 + 0.15 * (level - 1) - 0.1 * (workshop - level))));
    }

    /// <summary>Parts a workshop builds at the same time.</summary>
    public static int Benches(int workshop) => workshop switch { 0 => 0, < 3 => 1, _ => 2 };

    public const int MaxFacilityLevel = 5;

    /// <summary>Every level costs as much more as the first one did.</summary>
    public static long FacilityPrice(CareerClass cls, CareerFacility facility, int level) => Round(level * Scale(cls) * facility switch
    {
        CareerFacility.Workshop => 150_000,
        CareerFacility.Training => 120_000,
        CareerFacility.Marketing => 100_000,
        _ => 80_000
    });

    public static int ConstructionDays(int level) => 14 + 7 * level;

    /// <summary>Per week, for all levels of all facilities together.</summary>
    public static long Upkeep(CareerClass cls, int levels) => Round(1_000 * levels * Scale(cls));

    public static double WeeklyReputation(int marketing) => 0.1 * marketing;

    /// <summary>A teammate never gets better than this by training, and gains no more than <see cref="MaxTraining"/> in all.</summary>
    public const int TrainingCeiling = 95;

    public const double MaxTraining = 15;

    /// <summary>Rating a teammate gains in a week. Like in races it gets harder near the top.</summary>
    public static double WeeklyTraining(int training, double rating, double gained)
    {
        var gain = 0.07 * training * Math.Clamp((100 - rating) / 40, 0.2, 1);

        return Math.Max(0, Math.Min(gain, Math.Min(TrainingCeiling - rating, MaxTraining - gained)));
    }

    /// <summary>Wear a developed part is spared, per level.</summary>
    public const double WearSavedPerLevel = 0.06;

    /// <summary>A broken part costs at most what the team has left: being out of money must never park the car.</summary>
    public static long RepairPrice(CareerState state, CarPart part)
    {
        var car = state.Garage[0];
        var price = Round(PartPrice(state.Class, part, car.EngineSpec, car.Levels.GetValueOrDefault(part)) * RepairShare);

        return car.Wear.GetValueOrDefault(part) >= 100 ? Math.Min(price, state.Money) : price;
    }

    /// <summary>Average wear of a race on a part, in percent.</summary>
    public static double RaceWear(CareerCar car, CarPart part, int realMinutes)
    {
        var perSixHours = part switch
        {
            CarPart.Engine => 18,
            CarPart.Gearbox => 15,
            CarPart.Brakes => 28,
            CarPart.Suspension => 14,
            _ => 9
        };

        var wear = perSixHours * Math.Sqrt(realMinutes / 360.0);

        if (part == CarPart.Engine)
        {
            wear *= car.EngineSpec switch { EngineSpec.Endurance => 0.7, EngineSpec.Performance => 1.35, _ => 1 };
            wear *= car.EngineMode switch { EngineMode.Save => 0.75, EngineMode.Push => 1.35, _ => 1 };
        }

        return wear * (1 - WearSavedPerLevel * car.Levels.GetValueOrDefault(part));
    }

    /// <summary>How likely a worn part is to break in a race, 0-1.</summary>
    public static double FailureChance(double wear)
        => wear <= FailureFrom ? 0 : Math.Min(0.35, (wear - FailureFrom) / 30 * 0.35);

    /// <summary>
    /// Ballast (kg) and air restrictor (%) race.ini gives the car. A worn engine and electronics cost power, the
    /// other parts grip and braking, which Assetto Corsa can only express as weight. Developed parts open the restrictor.
    /// </summary>
    public static (int Ballast, int Restrictor) Handicap(CareerCar car)
    {
        double Fade(CarPart part) => Math.Clamp((car.Wear.GetValueOrDefault(part) - WornFrom) / (100 - WornFrom), 0, 1);

        var restrictor = BaseRestrictor
            + car.EngineSpec switch { EngineSpec.Performance => -1, EngineSpec.Endurance => 2, _ => 0 }
            + car.EngineMode switch { EngineMode.Push => -1, EngineMode.Save => 3, _ => 0 }
            - car.Levels.Sum(l => l.Value * RestrictorPerLevel(l.Key))
            + 12 * Fade(CarPart.Engine)
            + 4 * Fade(CarPart.Electronics);

        var ballast = 15 * Fade(CarPart.Gearbox) + 20 * Fade(CarPart.Brakes) + 20 * Fade(CarPart.Suspension);

        return ((int)Math.Round(ballast), Math.Max(0, (int)Math.Round(restrictor)));
    }

    /// <summary>Restrictor (%) one level of a part is worth. Only the engine makes power; the rest helps a little.</summary>
    public static double RestrictorPerLevel(CarPart part) => part == CarPart.Engine ? 0.4 : 0.15;

    /// <summary>Fewest rounds of a championship that is raced, so a title is never won in a single race.</summary>
    public const int MinChampionshipRounds = 3;

    public static bool HasChampionship(string series) => series != CareerCatalog.LeMans;

    /// <summary>Real points: IMSA's 350-point scale, the WEC's by race length, 25-18-15 in the Le Mans series.</summary>
    public static int Points(string series, int classPosition, int realMinutes)
    {
        if (series == CareerCatalog.LeMans)
        {
            return 0;
        }

        if (series == CareerCatalog.Imsa)
        {
            return classPosition switch
            {
                1 => 350,
                2 => 320,
                3 => 300,
                4 => 280,
                _ => Math.Max(10, 260 - (classPosition - 5) * 10)
            };
        }

        var table = series != CareerCatalog.Wec || realMinutes < 8 * 60
            ? StandardPoints
            : realMinutes >= 24 * 60 ? DayPoints : LongPoints;

        return classPosition <= table.Length ? table[classPosition - 1] : 0;
    }

    public static int QualifyingPoints(string series, int classPosition)
    {
        if (series == CareerCatalog.LeMans)
        {
            return 0;
        }

        if (series == CareerCatalog.Imsa)
        {
            return classPosition switch
            {
                1 => 35,
                2 => 32,
                3 => 30,
                4 => 28,
                _ => Math.Max(1, 26 - (classPosition - 5))
            };
        }

        return classPosition == 1 ? 1 : 0;
    }

    /// <summary>
    /// Rating earned by a race: a bonus for the result and more for beating the position the rating predicts.
    /// It gets harder the higher the rating already is.
    /// </summary>
    public static double RatingChange(double rating, int expectedPosition, int position)
    {
        var bonus = position switch { 1 => 1.2, <= 3 => 0.8, <= 5 => 0.4, <= 10 => 0.15, _ => 0 };
        var change = Math.Clamp((expectedPosition - position) * 0.12 + bonus, -0.8, 2.0);

        return change > 0 ? change * Math.Clamp((100 - rating) / 40, 0.2, 1) : change;
    }

    /// <summary>AI_LEVEL of a driver: the strongest gets the chosen level, a 60-rated amateur about 14 less.</summary>
    public static int AiLevel(double rating, int topLevel)
        => (int)Math.Round(Math.Clamp(topLevel - (99 - rating) * 0.35, 60, 100));

    /// <summary>Length of the race that is driven, in minutes.</summary>
    public static int RaceMinutes(int realMinutes, int percent)
        => Math.Clamp((int)Math.Round(realMinutes * percent / 100.0 / 5) * 5, 10, RaceFormRules.MaxTimedRaceMinutes);

    /// <summary>The longest time at the wheel that WEC and IMSA allow, in minutes.</summary>
    private const int MaxStint = 240;

    /// <summary>Every driver may drive this long, in minutes, so a race up to this length needs no change.</summary>
    private const int MinStint = 30;

    /// <summary>
    /// How long one driver may stay in the car, or null when the race is too short for driver changes. WEC and IMSA
    /// allow four hours at a time and want the whole crew to drive, so shorter races are split in three stints. Each may
    /// be 40% longer than a third, so the cars can stop at different times. Only the length that is driven counts, not
    /// that of the real race: three hours of Le Mans are driven like any other race of three hours.
    /// </summary>
    public static int? MaxStintMinutes(int raceMinutes)
    {
        if (raceMinutes <= MinStint)
        {
            return null;
        }

        return (int)Math.Round(Math.Clamp(raceMinutes * 1.4 / CrewSize, MinStint, MaxStint));
    }

    public static long Round(double amount) => (long)Math.Round(amount / 1000) * 1000;

    /// <summary>Drivers' pay is small enough for the hundreds to matter.</summary>
    public static long RoundPay(double amount) => (long)Math.Round(amount / 100) * 100;
}
