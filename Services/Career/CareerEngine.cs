using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>
/// Every change to a career, as plain functions on its state: no database, no game. Throws
/// <see cref="InvalidOperationException"/> with a message for the player when something is not allowed.
/// </summary>
public static partial class CareerEngine
{
    private const int LedgerLimit = 800;

    // ---------- Start and seasons ----------

    public static CareerState Create(CareerFormModel form, Random random)
    {
        var state = new CareerState
        {
            DriverName = Require(form.DriverName, "career.err.driverName"),
            Nationality = form.Nationality,
            TeamName = Require(form.TeamName, "career.err.teamName"),
            Logo = form.Logo,
            Class = form.Class,
            Roster = form.Roster,
            Lmp2Series = form.Lmp2Series == CareerCatalog.Alms ? CareerCatalog.Alms : CareerCatalog.Elms,
            Settings = form.Settings,
            Year = CareerCatalog.FirstYear,
            Today = new DateOnly(CareerCatalog.FirstYear, 1, 1),
            Rating = CareerRules.StartingRating,
            Reputation = CareerRules.StartingReputation,
            Garage = NewGarage()
        };

        if ((DriverNameProblem(state.DriverName, state.Roster) ?? TeamNameProblem(state.TeamName, state.Roster)) is { } problem)
        {
            throw new InvalidOperationException(AppText.Get(problem));
        }

        BuildSeason(state, random);

        var backers = CareerRules.BackersFor(state.Class);
        var backer = backers.FirstOrDefault(b => b.Name == form.Backer) ?? backers[0];
        state.Offers.RemoveAll(o => o.Slot == SponsorSlot.Title || o.Name == backer.Name);
        state.Sponsors.Add(new SponsorDeal
        {
            Name = backer.Name,
            Slot = SponsorSlot.Title,
            Weekly = backer.Weekly,
            SigningBonus = backer.Budget,
            Goal = backer.Goal,
            GoalCount = backer.GoalCount,
            GoalBonus = backer.GoalBonus
        });
        Book(state, LedgerKind.StartingBudget, backer.Budget, backer.Name);

        if (form.Teammate is { } mate)
        {
            Hire(state, mate.Name, mate.SeasonsLeft, mate.Salary, form.TeammateFee);
        }

        return state;
    }

    /// <summary>A team that exists only during the setup, so its first driver can be negotiated with.</summary>
    public static CareerState Draft(CareerBacker backer, CareerClass cls, CareerRoster? roster = null) => new()
    {
        Roster = roster,
        Class = cls,
        Year = CareerCatalog.FirstYear,
        Today = new DateOnly(CareerCatalog.FirstYear, 1, 1),
        Money = backer.Budget,
        Reputation = CareerRules.StartingReputation,
        Garage = NewGarage()
    };

    // Results are matched by name, so the player cannot share one with a driver or a team on the grid.

    /// <summary>Text keys for a name with other characters than plain letters (and digits, for a team) and spaces.</summary>
    public const string DriverNameLetters = "career.err.driverNameLetters";
    public const string TeamNameLetters = "career.err.teamNameLetters";

    /// <summary>The text key of what is wrong with the player's name; null when it can be used.</summary>
    public static string? DriverNameProblem(string? name, CareerRoster? roster = null)
        => string.IsNullOrWhiteSpace(name) ? "career.err.driverName"
            : !name.All(c => char.IsAsciiLetter(c) || c == ' ') ? DriverNameLetters
            : FindDriver(roster, name.Trim()) is not null ? (roster is null ? "career.err.driverTaken" : "career.err.ownDriverTaken")
            : null;

    /// <summary>The text key of what is wrong with the team's name; null when it can be used.</summary>
    public static string? TeamNameProblem(string? name, CareerRoster? roster = null)
        => string.IsNullOrWhiteSpace(name) ? "career.err.teamName"
            : !name.All(c => char.IsAsciiLetterOrDigit(c) || c == ' ') ? TeamNameLetters
            : roster?.HasTeam(name.Trim()) == true ? "career.err.ownTeamTaken"
            : roster is null && CareerCatalog.IsRealTeam(name.Trim()) ? "career.err.teamTaken"
            : null;

    private static string Require(string? value, string errorKey)
        => string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException(AppText.Get(errorKey)) : value.Trim();

    private static List<CareerCar> NewGarage()
        => Enumerable.Range(0, CareerRules.StartingCars).Select(_ => new CareerCar()).ToList();

    /// <summary>The series a class races in one season, IMSA always being one of them.</summary>
    public static IReadOnlyList<string> SeriesOf(CareerState state) => state.Class == CareerClass.Lmp2
        ? [CareerCatalog.Imsa, state.Lmp2Series == CareerCatalog.Alms ? CareerCatalog.Alms : CareerCatalog.Elms, CareerCatalog.LeMans]
        : [CareerCatalog.Wec, CareerCatalog.Imsa];

    private static void BuildSeason(CareerState state, Random random)
    {
        string[] weathers = ["3_clear", "3_clear", "4_mid_clear", "5_light_clouds", "6_mid_clouds", "7_heavy_clouds"];
        double[] angles = [-48, -16, 16, 48];

        state.Events = SeriesOf(state)
            .Select(CareerCatalog.FindSeries)
            .SelectMany(series => series.Rounds
                .Where(r => r.Classes.Contains(state.Class))
                .Select((r, index) => new CareerEvent
                {
                    Series = series.Key,
                    Round = index + 1,
                    Name = r.Name,
                    Circuit = r.Circuit,
                    Country = r.Country,
                    Date = new DateOnly(state.Year, r.Month, r.Day),
                    RealMinutes = r.Minutes,
                    Classes = r.Classes.ToList(),
                    Weather = weathers[random.Next(weathers.Length)],
                    SunAngle = angles[random.Next(angles.Length)]
                }))
            .OrderBy(e => e.Date)
            .ToList();

        state.SeasonOver = false;
        state.CalendarConfirmed = false;
        state.Launch = null;
        state.Sponsors.Clear();
        state.Offers = CreateOffers(state, random);
    }

    public static CareerPromotion? Promotion(CareerState state)
    {
        if (CareerRules.NextClass(state.Class) is not { } next)
        {
            return null;
        }

        var fee = CareerRules.PromotionFee(next);

        return new CareerPromotion(
            next,
            state.EarnedClasses.Contains(next),
            CareerRules.RatingNeeded(next),
            state.Rating >= CareerRules.RatingNeeded(next),
            fee,
            state.Money >= fee);
    }

    /// <summary>Starts the next season, in the same class or, when the team has earned it, one class up.</summary>
    public static void StartNextSeason(CareerState state, bool promote, string lmp2Series, Random random)
    {
        if (!state.SeasonOver)
        {
            throw new InvalidOperationException(AppText.Get("career.err.seasonRunning"));
        }

        if (promote)
        {
            var promotion = Promotion(state);

            if (promotion is not { Ready: true })
            {
                throw new InvalidOperationException(AppText.Get("career.err.promotion"));
            }

            Book(state, LedgerKind.Promotion, -promotion.Fee, CareerCatalog.ClassName(promotion.Class));
            state.Class = promotion.Class;
            state.Garage = NewGarage();

            // Everyone who has signed for the new season gets a car.
            while (state.Garage.Count <= state.Teammates.Count(t => t.Extended))
            {
                state.Garage.Add(new CareerCar());
            }

            state.TeamModel = DefaultModel(state);
            state.TeamSkin = null;
        }

        // Contracts end with the season, like those of the sponsors (see BuildSeason), unless they were extended.
        state.Teammates.RemoveAll(t => !t.Extended);
        state.Teammates.ForEach(t => t.Extended = false);
        state.Away.Clear();
        state.TransferOffers.Clear();
        FillSeats(state);
        state.Lmp2Series = lmp2Series == CareerCatalog.Alms ? CareerCatalog.Alms : CareerCatalog.Elms;
        state.Year++;
        state.Today = new DateOnly(state.Year, 1, 1);
        BuildSeason(state, random);
        ReceiveOffers(state, random, CareerRules.NewYearOfferChance);
    }

    private const string OwnCarPrefix = "car:";

    /// <summary>
    /// The team may race any installed car. One that stands for a real model of its class goes by that model;
    /// every other car gets an entry of its own, which no rival uses.
    /// </summary>
    public static void SetTeamCar(CareerState state, string carId, string name)
    {
        foreach (var old in state.Cars.Keys.Where(k => k.StartsWith(OwnCarPrefix, StringComparison.Ordinal)).ToList())
        {
            state.Cars.Remove(old);
        }

        var model = CareerCatalog.Models.FirstOrDefault(m => m.Class == state.Class && state.Cars.GetValueOrDefault(m.Key) == carId)?.Key;

        state.TeamModel = model ?? OwnCarPrefix + carId;
        state.TeamCarName = model is null ? name : null;
        state.TeamSkin = null;

        if (model is null)
        {
            state.Cars[state.TeamModel] = carId;
        }
    }

    /// <summary>The name of a car on this career's grid.</summary>
    public static string CarName(CareerState state, string model)
        => CareerCatalog.FindModel(model)?.Name ?? RivalCarName(state, model) ?? (model == state.TeamModel ? state.TeamCarName : null) ?? model;

    private const string RivalCarPrefix = "rival:";

    private static string? RivalCarName(CareerState state, string model)
        => model.StartsWith(RivalCarPrefix, StringComparison.Ordinal) ? state.Roster?.CarNames.GetValueOrDefault(model[RivalCarPrefix.Length..]) : null;

    // ---------- Who races: the real world, or the user's own teams and drivers ----------

    public static IReadOnlyList<CareerDriver> DriversOf(CareerState state) => state.Roster?.Drivers ?? CareerCatalog.Drivers;

    public static CareerDriver? FindDriver(CareerRoster? roster, string name)
        => roster is null ? CareerCatalog.FindDriver(name) : roster.Find(name);

    private static IReadOnlyList<CareerEntry> Entries(CareerState state, string series)
        => state.Roster?.Entries ?? CareerCatalog.FindSeries(series).Entries;

    /// <summary>
    /// Gives the user's own drivers their cars. One without a car takes turns on the installed models of the class,
    /// so they show up in the career's setup and can be changed there.
    /// </summary>
    public static void PrepareRoster(CareerState state)
    {
        if (state.Roster is not { } roster)
        {
            return;
        }

        var borrowed = 0;

        roster.Entries = roster.Entries.Select(entry =>
        {
            if (roster.Cars.TryGetValue(entry.Drivers[0], out var car))
            {
                state.Cars[RivalCarPrefix + car] = car;

                return entry with { Model = RivalCarPrefix + car };
            }

            var models = CareerCatalog.Models.Where(m => m.Class == entry.Class).ToList();
            var installed = models.Where(m => state.Cars.ContainsKey(m.Key)).ToList();

            return entry with { Model = installed.Count > 0 ? installed[borrowed++ % installed.Count].Key : models[0].Key };
        }).ToList();
    }

    /// <summary>The first model of the team's class that has an installed car, otherwise the first of the class.</summary>
    public static string DefaultModel(CareerState state)
    {
        var models = CareerCatalog.Models.Where(m => m.Class == state.Class).ToList();

        return (models.FirstOrDefault(m => state.Cars.ContainsKey(m.Key)) ?? models[0]).Key;
    }

    // ---------- Calendar ----------

    /// <summary>Why the chosen rounds do not make a season, or null when they do.</summary>
    public static string? CalendarProblem(CareerState state)
    {
        var championships = state.Events.Where(e => CareerRules.HasChampionship(e.Series))
            .GroupBy(e => e.Series)
            .Select(g => (Series: g.Key, Rounds: g.Count(e => !e.Skipped)))
            .ToList();

        if (championships.FirstOrDefault(c => c.Rounds is > 0 and < CareerRules.MinChampionshipRounds) is { Series: not null } small)
        {
            return AppText.Get("career.review.tooFew", CareerCatalog.FindSeries(small.Series).Name, CareerRules.MinChampionshipRounds);
        }

        return championships.All(c => c.Rounds == 0) ? AppText.Get("career.review.noChampionship") : null;
    }

    /// <summary>
    /// Takes the skipped rounds off the season for everyone, so they cost no points. Sponsors ask for, and pay,
    /// less in a shorter season.
    /// </summary>
    public static void ConfirmCalendar(CareerState state)
    {
        if (!state.IsReviewingCalendar)
        {
            return;
        }

        if (CalendarProblem(state) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        var before = state.Events.Count;
        state.Events.RemoveAll(e => e.Skipped);
        var share = state.Events.Count / (double)before;

        foreach (var series in state.Events.GroupBy(e => e.Series))
        {
            var round = 0;

            foreach (var ev in series)
            {
                ev.Round = ++round;
            }
        }

        foreach (var deal in state.Sponsors.Concat(state.Offers).Where(_ => share < 1))
        {
            deal.GoalCount = Math.Max(1, (int)Math.Round(deal.GoalCount * share));
            deal.GoalBonus = CareerRules.Round(deal.GoalBonus * share);
        }

        state.CalendarConfirmed = true;
    }

    /// <summary>Lets days pass, at most up to the next race. Sponsors pay every Monday.</summary>
    public static void Advance(CareerState state, int days = 1)
    {
        if (state.SeasonOver || state.NextEvent is not { } next)
        {
            throw new InvalidOperationException(AppText.Get("career.err.seasonOver"));
        }

        if (state.IsRaceWeek)
        {
            throw new InvalidOperationException(AppText.Get("career.err.raceWeek"));
        }

        var until = state.Today.AddDays(days);
        PassDays(state, next.Date < until ? next.Date : until);
    }

    private static void PassDays(CareerState state, DateOnly until)
    {
        while (state.Today < until)
        {
            state.Today = state.Today.AddDays(1);
            state.TransferOffers.RemoveAll(o => o.Expires < state.Today);

            if (state.Today.DayOfWeek != DayOfWeek.Monday)
            {
                continue;
            }

            foreach (var sponsor in state.Sponsors)
            {
                Book(state, LedgerKind.SponsorWeekly, sponsor.Weekly, sponsor.Name);
            }

            ReceiveOffers(state, Random.Shared);
        }
    }

    // ---------- Installed content ----------

    /// <summary>The real models on this season's grids that no installed car stands in for yet.</summary>
    public static List<CareerModel> MissingCars(CareerState state)
        => CareerCatalog.Models.Where(m => NeedsModel(state, m) && !state.Cars.ContainsKey(m.Key)).ToList();

    public static List<string> MissingTracks(CareerState state)
        => state.Events.Where(e => !e.Skipped).Select(e => e.Circuit).Distinct()
            .Where(c => string.IsNullOrWhiteSpace(state.Tracks.GetValueOrDefault(c)?.TrackName))
            .ToList();

    /// <summary>Every car and track of the season is chosen, so any race can start.</summary>
    public static bool IsReady(CareerState state) => MissingCars(state).Count == 0 && MissingTracks(state).Count == 0;

    public static bool NeedsModel(CareerState state, CareerModel model)
        => model.Key == state.TeamModel || state.Events.Any(e => !e.Skipped && e.Classes.Contains(model.Class)
            && Entries(state, e.Series).Any(n => n.Model == model.Key));

    /// <summary>Lets installed cars of the same class stand in for the missing ones, each as rarely as possible.</summary>
    public static void FillMissingCars(CareerState state)
    {
        foreach (var model in MissingCars(state))
        {
            var candidates = CareerCatalog.Models.Where(m => m.Class == model.Class && state.Cars.ContainsKey(m.Key))
                .Select(m => state.Cars[m.Key]).ToList();

            if (candidates.Count > 0)
            {
                state.Cars[model.Key] = candidates.Distinct().OrderBy(c => candidates.Count(x => x == c)).First();
            }
        }
    }

    // ---------- Sponsors ----------

    private static readonly string[] SponsorNames =
    [
        "Apexline", "Borealis Oil", "Volta Racing Fuel", "Cobalt Energy", "Driftwood Coffee", "Everpeak", "Falcon Tools", "Gridstone",
        "Halcyon Air", "Ironbridge Steel", "Juniper Bank", "Kestrel Watches", "Lumen Optics", "Meridian Freight",
        "Northwind Data", "Orbital Telecom", "Pinnacle Tyres", "Quartz Systems", "Redwood Capital"
    ];

    private static List<SponsorDeal> CreateOffers(CareerState state, Random random)
    {
        var names = new Queue<string>(SponsorNames.OrderBy(_ => random.Next()));
        var races = state.Events.Count;
        // Sponsors like a well-known team, and a driver who brings the car home in one piece.
        var standing = 0.8 + state.Reputation / 100.0 + (state.SafetyRating - CareerRules.StartingRating) / 200;
        var offers = new List<SponsorDeal>();

        foreach (var slot in Enum.GetValues<SponsorSlot>())
        {
            var weekly = slot switch { SponsorSlot.Title => 18_000, SponsorSlot.Technical => 10_000, SponsorSlot.Associate => 6_000, _ => 5_000 }
                * standing * CareerRules.Scale(state.Class);

            // From safe money to a gamble on results.
            offers.Add(Offer(slot, weekly * 1.1, 2, SponsorGoal.TopTens, races / 2, 6));
            offers.Add(Offer(slot, weekly * 0.9, 4, SponsorGoal.Podiums, Math.Max(2, races / 5), 18));
            offers.Add(Offer(slot, weekly * 0.7, 6, SponsorGoal.Wins, Math.Max(1, races / 8), 36));
        }

        return offers;

        SponsorDeal Offer(SponsorSlot slot, double weekly, double signing, SponsorGoal goal, int count, double bonus)
        {
            weekly *= 0.95 + random.NextDouble() * 0.1;

            return new SponsorDeal
            {
                Name = names.TryDequeue(out var name) ? name : "Sponsor",
                Slot = slot,
                Weekly = CareerRules.Round(weekly),
                SigningBonus = CareerRules.Round(weekly * signing),
                Goal = goal,
                GoalCount = Math.Max(1, count),
                GoalBonus = CareerRules.Round(weekly * bonus)
            };
        }
    }

    /// <summary>Sponsors commit to a whole season, so they only sign before its first race.</summary>
    public static bool SponsorsOpen(CareerState state)
        => !state.SeasonOver && state.Events.All(e => e.Status == CareerEventStatus.Pending);

    /// <summary>The driver's level opens this place. A place already taken stays taken if the rating drops.</summary>
    public static bool HasPlace(CareerState state, SponsorSlot slot) => (int)slot < CareerRules.SponsorPlaces(CareerRules.Tier(state.Rating));

    /// <summary>The places a sponsor can be signed for now.</summary>
    public static IEnumerable<SponsorSlot> FreePlaces(CareerState state)
        => SponsorsOpen(state)
            ? Enum.GetValues<SponsorSlot>().Where(slot => HasPlace(state, slot)
                && state.Sponsors.All(s => s.Slot != slot) && state.Offers.Any(o => o.Slot == slot))
            : [];

    /// <summary>Signs a sponsor for the rest of the season. A slot holds one sponsor.</summary>
    public static void SignSponsor(CareerState state, Guid offerId)
    {
        var offer = state.Offers.FirstOrDefault(o => o.Id == offerId)
            ?? throw new InvalidOperationException(AppText.Get("career.err.offerGone"));

        if (!FreePlaces(state).Contains(offer.Slot))
        {
            throw new InvalidOperationException(AppText.Get("career.err.sponsorPlace"));
        }

        state.Offers.RemoveAll(o => o.Slot == offer.Slot);
        state.Sponsors.Add(offer);
        Book(state, LedgerKind.SponsorSigning, offer.SigningBonus, offer.Name);
    }

    // ---------- Drivers ----------

    public static CareerDemands Demands(CareerState state, CareerDriver driver) => new(
        state.Money,
        CareerRules.SigningFee(driver.Rating, 1),
        state.Reputation,
        CareerRules.ReputationNeeded(driver.Rating),
        CareerRules.Condition(state.Garage[0]),
        CareerRules.ConditionNeeded(driver.Rating));

    /// <summary>The talks with a driver, or how they would start.</summary>
    public static CareerTalk TalkWith(CareerState state, string name)
        => state.Talks.FirstOrDefault(t => t.Driver == name && state.Today < t.Started.AddDays(CareerRules.TalkPauseDays))
            ?? new CareerTalk { Driver = name, Started = state.Today, OffersLeft = CareerRules.TalkOffers };

    /// <summary>
    /// Puts an offer on the table. The driver signs when salary and signing fee together reach what they secretly
    /// settle for, and otherwise comes down a little; a very low offer costs twice the patience.
    /// </summary>
    public static CareerOfferReply Offer(CareerState state, string name, int seasons, long salary, long fee)
    {
        var driver = FindDriver(state.Roster, name)
            ?? throw new InvalidOperationException(AppText.Get("career.err.driverUnknown"));
        var talk = TalkWith(state, name);

        if (talk.OffersLeft <= 0 || !Demands(state, driver).Met)
        {
            throw new InvalidOperationException(AppText.Get("career.talk.declinedText", name));
        }

        seasons = Math.Clamp(seasons, 1, CareerRules.MaxContractSeasons);
        var value = 0.5 * Math.Min(1.5, salary / (double)CareerRules.Salary(driver.Rating))
            + 0.5 * Math.Min(1.5, fee / (double)CareerRules.SigningFee(driver.Rating, seasons));
        var reserve = CareerRules.Reserve(name);

        if (value >= reserve)
        {
            Hire(state, name, seasons, salary, fee);
            state.Talks.RemoveAll(t => t.Driver == name);
            return CareerOfferReply.Accepted;
        }

        var insulted = value < reserve - 0.2;
        talk.OffersLeft = Math.Max(0, talk.OffersLeft - (insulted ? 2 : 1));
        talk.Ask = insulted ? talk.Ask : (talk.Ask + reserve) / 2;
        state.Talks.RemoveAll(t => t.Driver == name);
        state.Talks.Add(talk);

        return talk.OffersLeft == 0 ? CareerOfferReply.LeftTheTable : insulted ? CareerOfferReply.Insulted : CareerOfferReply.Countered;
    }

    /// <summary>Signs a driver, on the asking price unless other terms were agreed.</summary>
    public static void Hire(CareerState state, string name, int seasons, long? agreedSalary = null, long? agreedFee = null)
    {
        var driver = FindDriver(state.Roster, name)
            ?? throw new InvalidOperationException(AppText.Get("career.err.driverUnknown"));

        if (state.Teammates.Any(t => t.Name == driver.Name) || state.Away.Any(a => a.Name == driver.Name && a.Contract is not null))
        {
            throw new InvalidOperationException(AppText.Get("career.err.alreadyHired"));
        }

        if (FreeSeats(state) <= 0)
        {
            throw new InvalidOperationException(AppText.Get("career.err.noSeat"));
        }

        seasons = Math.Clamp(seasons, 1, CareerRules.MaxContractSeasons);
        var fee = agreedFee ?? CareerRules.SigningFee(driver.Rating, seasons);
        RequireMoney(state, fee);
        state.Away.RemoveAll(a => a.Name == driver.Name);

        // After the last race a driver signs for the next season, in the car of one who leaves.
        if (state.SeasonOver && state.Teammates.Count >= state.Garage.Count - 1)
        {
            state.Teammates.Remove(state.Teammates.First(t => !t.Extended));
        }

        state.Teammates.Add(new CareerTeammate
        {
            Extended = state.SeasonOver,
            Name = driver.Name,
            Salary = agreedSalary ?? CareerRules.Salary(driver.Rating),
            SeasonsLeft = seasons
        });
        FillSeats(state);
        Book(state, LedgerKind.SigningFee, -fee, driver.Name);
    }

    /// <summary>Ends a contract early. The car stays with the team; the later teammate moves with their own car.</summary>
    public static void Release(CareerState state, string name)
    {
        var index = state.Teammates.FindIndex(t => t.Name == name);

        if (index < 0)
        {
            return;
        }

        // Keep each remaining teammate in the car they have been driving.
        var car = state.Garage[index + 1];
        state.Garage.RemoveAt(index + 1);
        state.Garage.Add(car);
        state.Teammates.RemoveAt(index);
        state.TransferOffers.RemoveAll(o => o.Driver == name);
        FillSeats(state);
    }

    // ---------- Seats of the rivals ----------

    /// <summary>Drivers who step in when nobody is without a team. They exist only in a career.</summary>
    private static readonly string[] Rookies =
        ["Adrian Velk", "Niko Aaltvik", "Elias Brandvoll", "Mateo Quillara", "Jonas Perrick", "Tomas Reinholt"];

    /// <summary>
    /// Who drives each rival car: a driver bought or borrowed from the player, or else its first driver the player has not hired and who is not in another car, or the
    /// replacement of the one who left.
    /// </summary>
    private static List<(CareerEntry Entry, CareerDriver Driver)> Seats(CareerState state, IEnumerable<CareerEntry> entries, IReadOnlySet<string> hired)
    {
        var taken = new HashSet<string>(hired, StringComparer.OrdinalIgnoreCase);
        var seats = new List<(CareerEntry, CareerDriver)>();
        var guests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var guest = entry.Class == state.Class ? state.Away.FirstOrDefault(a => a.Team == entry.Team && guests.Add(a.Name)) : null;
            var driver = (guest is null ? null : FindDriver(state.Roster, guest.Name))
                ?? entry.Drivers.Where(d => !taken.Contains(d)).Select(d => FindDriver(state.Roster, d)).FirstOrDefault(d => d is not null)
                ?? entry.Drivers.Where(hired.Contains).Select(d => state.Replacements.GetValueOrDefault(d)).FirstOrDefault(d => d is not null && !taken.Contains(d.Name));

            if (driver is not null)
            {
                taken.Add(driver.Name);
                seats.Add((entry, driver));
            }
        }

        return seats;
    }

    /// <summary>Everyone who is not in their usual seat: the player's teammates, and those sold or lent to another team.</summary>
    private static HashSet<string> Hired(CareerState state)
        => state.Teammates.Select(t => t.Name).Concat(state.Away.Select(a => a.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Finds a replacement for every hired driver who had a seat, and sends home those whose predecessor is back. The
    /// closest free driver by rating steps in, so the team stays about as strong. Safe to call at any time.
    /// </summary>
    public static void FillSeats(CareerState state)
    {
        var hired = Hired(state);
        var entries = (state.Roster?.Entries ?? CareerCatalog.Series.SelectMany(s => s.Entries)).SelectMany(e => e.Drivers)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var back in state.Replacements.Where(r => !hired.Contains(r.Key) || hired.Contains(r.Value.Name)).Select(r => r.Key).ToList())
        {
            state.Replacements.Remove(back);
        }

        foreach (var name in hired.Where(n => entries.Contains(n) && !state.Replacements.ContainsKey(n)))
        {
            var rating = FindDriver(state.Roster, name)?.Rating ?? 0;
            bool IsFree(string other) => !hired.Contains(other) && state.Replacements.Values.All(r => r.Name != other)
                && !string.Equals(other, state.DriverName, StringComparison.OrdinalIgnoreCase);

            state.Replacements[name] = DriversOf(state)
                .Where(d => !entries.Contains(d.Name) && IsFree(d.Name))
                .OrderBy(d => Math.Abs(d.Rating - rating))
                .ThenBy(d => d.Name, StringComparer.Ordinal)
                .FirstOrDefault()
                ?? new CareerDriver(Rookies.First(r => IsFree(r) && FindDriver(state.Roster, r) is null), null, Math.Max(55, rating - 6));
        }
    }

    /// <summary>
    /// What a hired driver's move means for the rival team they came from: the team, and who drives the car while they
    /// are away. Null for a driver who had no seat in this season's series.
    /// </summary>
    public static CareerSeatChange? SeatChange(CareerState state, string name)
    {
        var hired = Hired(state);
        var without = hired.Where(h => !string.Equals(h, name, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var series in SeriesOf(state))
        {
            var old = Seats(state, Entries(state, series), without).FirstOrDefault(s => string.Equals(s.Driver.Name, name, StringComparison.OrdinalIgnoreCase));

            if (old.Entry is not null && Seats(state, Entries(state, series), hired).FirstOrDefault(s => ReferenceEquals(s.Entry, old.Entry)) is { Driver: { } next })
            {
                return new CareerSeatChange(old.Entry.Team, next.Name);
            }
        }

        return null;
    }

    // ---------- Garage ----------

    public static void BuyCar(CareerState state)
    {
        if (state.Garage.Count >= CareerRules.MaxCars)
        {
            throw new InvalidOperationException(AppText.Get("career.err.maxCars", CareerRules.MaxCars));
        }

        var price = CareerRules.CarPrice(state.Class);
        RequireMoney(state, price);
        state.Garage.Add(new CareerCar());
        Book(state, LedgerKind.NewCar, -price);
    }

    /// <summary>Buys and fits a new part to the player's car. An engine comes in the chosen specification.</summary>
    public static void ReplacePart(CareerState state, CarPart part, EngineSpec spec = EngineSpec.Standard)
    {
        var car = state.Garage[0];
        var price = CareerRules.PartPrice(state.Class, part, spec);

        RequireMoney(state, price);
        car.Wear[part] = 0;

        if (part == CarPart.Engine)
        {
            car.EngineSpec = spec;
        }

        Book(state, LedgerKind.Part, -price, part.ToString());
    }

    /// <summary>Patches a badly worn or broken part up for less than a new one; it stays half worn.</summary>
    public static void RepairPart(CareerState state, CarPart part)
    {
        var car = state.Garage[0];

        if (car.Wear.GetValueOrDefault(part) <= CareerRules.RepairedWear)
        {
            return;
        }

        var price = CareerRules.RepairPrice(state, part);
        RequireMoney(state, price);
        car.Wear[part] = CareerRules.RepairedWear;
        Book(state, LedgerKind.Part, -price, part.ToString());
    }

    private static void RequireMoney(CareerState state, long amount)
    {
        if (state.Money < amount)
        {
            throw new InvalidOperationException(AppText.Get("career.err.money"));
        }
    }

    /// <summary>Pays a bill as far as the money goes, so the balance never drops below zero. Returns what was paid.</summary>
    private static long Pay(CareerState state, LedgerKind kind, long amount, string? detail)
    {
        var paid = Math.Clamp(amount, 0, Math.Max(0, state.Money));

        if (paid > 0)
        {
            Book(state, kind, -paid, detail);
        }

        return paid;
    }

    private static void Book(CareerState state, LedgerKind kind, long amount, string? detail = null)
    {
        state.Money += amount;
        state.Ledger.Insert(0, new LedgerLine { Date = state.Today, Kind = kind, Amount = amount, Detail = detail });

        if (state.Ledger.Count > LedgerLimit)
        {
            state.Ledger.RemoveRange(LedgerLimit, state.Ledger.Count - LedgerLimit);
        }
    }

    // ---------- Grid ----------

    /// <summary>
    /// The cars of an event, fastest class first and by rating within a class. The team's cars that can race are
    /// always in; the rest of the space goes to the strongest entries, with at least half for the team's class.
    /// </summary>
    public static List<CareerGridCar> BuildGrid(CareerState state, CareerEvent ev, int capacity)
    {
        var hired = Hired(state);
        var team = new List<CareerGridCar>();

        for (var i = 0; i < state.Garage.Count; i++)
        {
            // Only the player's own car wears; the crew looks after the others.
            if (i == 0 && !state.Garage[i].CanRace)
            {
                continue;
            }

            if (i == 0)
            {
                team.Add(new(state.DriverName, state.Nationality, state.TeamName, state.Class, state.TeamModel, state.Rating, 0));
            }
            else if (i <= state.Teammates.Count && FindDriver(state.Roster, state.Teammates[i - 1].Name) is { } mate)
            {
                team.Add(new(mate.Name, mate.Nationality, state.TeamName, state.Class, state.TeamModel, mate.Rating, i));
            }
        }

        var rivals = new List<CareerGridCar>();

        foreach (var (entry, driver) in Seats(state, Entries(state, ev.Series).Where(e => ev.Classes.Contains(e.Class)), hired))
        {
            rivals.Add(new(driver.Name, driver.Nationality, entry.Team, entry.Class, entry.Model, driver.Rating, null));
        }

        var byClass = rivals
            .GroupBy(r => r.Class)
            .ToDictionary(g => g.Key, g => new Queue<CareerGridCar>(g.OrderByDescending(r => r.Rating).ThenBy(r => r.Driver, StringComparer.Ordinal)));

        var grid = new List<CareerGridCar>(team);
        var ownClassTarget = Math.Max(team.Count, (int)Math.Ceiling(capacity * 0.5));

        while (byClass.TryGetValue(state.Class, out var own) && own.Count > 0 && grid.Count < Math.Min(ownClassTarget, capacity))
        {
            grid.Add(own.Dequeue());
        }

        // Then one car per class in turn, so every class keeps a real field.
        while (grid.Count < capacity && byClass.Values.Any(q => q.Count > 0))
        {
            foreach (var cls in ev.Classes.OrderBy(c => c == state.Class))
            {
                if (grid.Count < capacity && byClass.TryGetValue(cls, out var queue) && queue.Count > 0)
                {
                    grid.Add(queue.Dequeue());
                }
            }
        }

        return OrderGrid(grid, ev.Qualifying);
    }

    /// <summary>The qualifying result of a race. One from before times were kept has the order only.</summary>
    public static List<CareerResultRow> QualifyingRows(CareerState state, CareerEvent ev)
    {
        if (ev.QualifyingResults.Count > 0 || ev.Qualifying.Count == 0)
        {
            return ev.QualifyingResults;
        }

        // A finished race knows who drove for whom then; before it, that is the grid of today.
        var cars = ev.Results.Count > 0
            ? ev.Results.Select(r => (r.Driver, r.Team, r.Class, r.IsPlayer, r.IsTeam))
            : BuildGrid(state, ev, CareerSettings.FullGrid).Select(c => (c.Driver, c.Team, c.Class, c.IsPlayer, c.IsTeam));
        var byName = cars.DistinctBy(c => c.Driver, StringComparer.OrdinalIgnoreCase).ToDictionary(c => c.Driver, StringComparer.OrdinalIgnoreCase);
        var inClass = new Dictionary<CareerClass, int>();
        var rows = new List<CareerResultRow>();

        foreach (var name in ev.Qualifying)
        {
            if (!byName.TryGetValue(name, out var car))
            {
                continue;
            }

            inClass[car.Class] = inClass.GetValueOrDefault(car.Class) + 1;
            rows.Add(new CareerResultRow
            {
                Driver = car.Driver,
                Team = car.Team,
                Class = car.Class,
                Position = rows.Count + 1,
                ClassPosition = inClass[car.Class],
                IsPlayer = car.IsPlayer,
                IsTeam = car.IsTeam
            });
        }

        return rows;
    }

    private static List<CareerGridCar> OrderGrid(IEnumerable<CareerGridCar> cars, IReadOnlyList<string> qualifying)
    {
        var order = qualifying.Select((name, index) => (name, index)).DistinctBy(q => q.name).ToDictionary(q => q.name, q => q.index);

        return cars
            .OrderByDescending(c => c.Class)
            .ThenBy(c => order.GetValueOrDefault(c.Driver, int.MaxValue))
            .ThenByDescending(c => c.Rating)
            .ThenBy(c => c.Driver, StringComparer.Ordinal)
            .ToList();
    }

    // ---------- Results ----------

    /// <summary>A race run by the dashboard: rating plus luck, with the odd retirement.</summary>
    public static List<CareerResultRow> Simulate(CareerState state, CareerEvent ev, IReadOnlyList<CareerGridCar> grid, Random random)
    {
        var minutes = CareerRules.RaceMinutes(ev.RealMinutes, state.Settings.LengthPercent);

        var cars = grid
            .Select(car =>
            {
                var pace = car.Rating + Gaussian(random) * 5;

                if (car.IsPlayer)
                {
                    var (ballast, restrictor) = CareerRules.Handicap(state.Garage[0]);
                    pace -= (restrictor - CareerRules.BaseRestrictor) * 0.7 + ballast * 0.12;
                }

                return (Car: car, Pace: pace, Retired: random.NextDouble() < 0.06, Fraction: random.NextDouble() * 0.6);
            })
            .ToList();

        var rows = new List<CareerResultRow>();

        foreach (var cls in cars.GroupBy(c => c.Car.Class).OrderByDescending(g => g.Key))
        {
            var lapMinutes = cls.Key switch { CareerClass.Hypercar => 1.75, CareerClass.Lmp2 => 1.85, _ => 2.05 };
            var laps = Math.Max(1, (int)(minutes / lapMinutes));
            var position = 0;

            foreach (var (car, _, retired, fraction) in cls.OrderBy(c => c.Retired).ThenByDescending(c => c.Retired ? c.Fraction * 100 : c.Pace))
            {
                position++;
                rows.Add(new CareerResultRow
                {
                    Driver = car.Driver,
                    Team = car.Team,
                    Class = car.Class,
                    ClassPosition = position,
                    Laps = retired ? (int)(laps * fraction) : Math.Max(1, laps - position / 6),
                    IsPlayer = car.IsPlayer,
                    IsTeam = car.IsTeam
                });
            }
        }

        // Retired cars drop behind everyone who finished, whatever their class.
        var ordered = rows.OrderByDescending(r => r.Laps).ThenByDescending(r => r.Class).ThenBy(r => r.ClassPosition).ToList();

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].Position = i + 1;
        }

        return rows;
    }

    private static double Gaussian(Random random)
        => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    /// <summary>Stores a race result and works out what it means: points, money, wear, rating, reputation.</summary>
    public static void FinishEvent(CareerState state, CareerEvent ev, List<CareerResultRow> rows, bool simulated, Random random,
        CareerIncidents? incidents = null)
    {
        if (ev.Status != CareerEventStatus.Pending)
        {
            throw new InvalidOperationException(AppText.Get("career.err.eventDone"));
        }

        PassDays(state, ev.Date);
        AwardPoints(ev, rows);

        var report = new CareerRaceReport { Simulated = simulated };
        var teamRows = rows.Where(r => r.IsTeam).ToList();

        foreach (var row in teamRows)
        {
            var prize = CareerRules.Prize(state.Class, row.ClassPosition, ev.RealMinutes);
            Book(state, LedgerKind.Prize, prize, $"{ev.Name}: {row.Driver} P{row.ClassPosition}");
            report.Prize += prize;
        }

        report.SponsorBonus = CountSponsorGoals(state, teamRows);

        // The bills come after all the income of the weekend. A teammate the team cannot pay in full leaves.
        report.Costs += teamRows.Sum(_ => Pay(state, LedgerKind.EntryCost, CareerRules.EntryCost(state.Class), ev.Name));

        foreach (var mate in state.Teammates.Where(t => teamRows.Any(r => r.Driver == t.Name)).ToList())
        {
            var paid = Pay(state, LedgerKind.Salary, mate.Salary, mate.Name);
            report.Costs += paid;

            if (paid < mate.Salary)
            {
                report.LeftUnpaid.Add(mate.Name);
                Release(state, mate.Name);
            }
        }

        // Only driving earns a rating; a simulated race is just points and money.
        if (!simulated && rows.FirstOrDefault(r => r.IsPlayer) is { } player)
        {
            var expected = 1 + rows.Count(r => r.Class == state.Class && !r.IsPlayer
                && ((FindDriver(state.Roster, r.Driver) ?? state.Replacements.Values.FirstOrDefault(d => d.Name == r.Driver))?.Rating ?? 0) > state.Rating);
            var before = state.Rating;
            state.Rating = Math.Clamp(state.Rating + CareerRules.RatingChange(state.Rating, expected, player.ClassPosition), 40, 99);
            report.RatingChange = state.Rating - before;

            if (incidents is not null)
            {
                before = state.SafetyRating;
                state.SafetyRating = Math.Clamp(before + CareerRules.SafetyChange(before, incidents, player.Laps), 40, 99);
                report.SafetyChange = state.SafetyRating - before;
                report.Incidents = incidents;
            }
        }

        if (teamRows.Count > 0)
        {
            var best = teamRows.Min(r => r.ClassPosition);
            state.Reputation = Math.Clamp(state.Reputation + best switch { 1 => 3, <= 3 => 2, <= 10 => 1, _ => -1 }, 0, 100);
        }

        WearCar(state, ev, teamRows, report, random);

        ev.Results = rows;
        ev.Report = report;
        Close(state, ev, CareerEventStatus.Finished);
    }

    /// <summary>Sits a race out: it is run without the team, which earns nothing, pays nothing and wears nothing.</summary>
    public static void Withdraw(CareerState state, CareerEvent ev, Random random)
    {
        if (ev.Status != CareerEventStatus.Pending)
        {
            throw new InvalidOperationException(AppText.Get("career.err.eventDone"));
        }

        PassDays(state, ev.Date);
        ev.Qualifying.Clear();
        ev.QualifyingResults.Clear();

        var rows = Simulate(state, ev, BuildGrid(state, ev, state.Settings.GridLimit).Where(c => !c.IsTeam).ToList(), random);
        AwardPoints(ev, rows);
        ev.Results = rows;
        Close(state, ev, CareerEventStatus.Withdrawn);
    }

    private static void AwardPoints(CareerEvent ev, List<CareerResultRow> rows)
    {
        var qualifyingPosition = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var cls in rows.GroupBy(r => r.Class))
        {
            var leaderLaps = cls.Max(r => r.Laps);

            foreach (var row in cls)
            {
                row.Points = row.Laps > 0 && row.Laps >= leaderLaps * CareerRules.ClassifiedShare
                    ? CareerRules.Points(ev.Series, row.ClassPosition, ev.RealMinutes)
                    : 0;
            }

            var members = cls.ToDictionary(r => r.Driver, StringComparer.OrdinalIgnoreCase);
            var position = 0;

            foreach (var name in ev.Qualifying)
            {
                if (members.TryGetValue(name, out var row) && qualifyingPosition.TryAdd(name, ++position))
                {
                    row.Points += CareerRules.QualifyingPoints(ev.Series, position);
                }
            }
        }
    }

    private static long CountSponsorGoals(CareerState state, List<CareerResultRow> teamRows)
    {
        if (teamRows.Count == 0)
        {
            return 0;
        }

        // A goal counts races, not cars: the best car of the weekend decides.
        var best = teamRows.Min(r => r.ClassPosition);
        var paid = 0L;

        foreach (var sponsor in state.Sponsors.Where(s => !s.GoalReached))
        {
            if (best > sponsor.Goal switch { SponsorGoal.Wins => 1, SponsorGoal.Podiums => 3, _ => 10 })
            {
                continue;
            }

            sponsor.GoalProgress++;

            if (sponsor.GoalReached)
            {
                Book(state, LedgerKind.SponsorBonus, sponsor.GoalBonus, sponsor.Name);
                paid += sponsor.GoalBonus;
            }
        }

        return paid;
    }

    private static void WearCar(CareerState state, CareerEvent ev, List<CareerResultRow> teamRows, CareerRaceReport report, Random random)
    {
        if (!teamRows.Any(r => r.IsPlayer))
        {
            return;
        }

        var car = state.Garage[0];

        foreach (var part in Enum.GetValues<CarPart>())
        {
            var wear = car.Wear.GetValueOrDefault(part)
                + CareerRules.RaceWear(car, part, ev.RealMinutes) * (0.85 + random.NextDouble() * 0.3);

            if (random.NextDouble() < CareerRules.FailureChance(wear))
            {
                wear = 100;
            }

            car.Wear[part] = Math.Min(100, wear);

            if (wear >= 100)
            {
                report.Broken.Add(new CareerBrokenPart(0, part));
            }
        }
    }

    private static void Close(CareerState state, CareerEvent ev, CareerEventStatus status)
    {
        ev.Status = status;

        if (state.Launch?.EventId == ev.Id)
        {
            state.Launch.Completed = true;
        }

        var ended = EndLoans(state, all: state.NextEvent is null);
        ev.Report?.LoansEnded.AddRange(ended);

        if (state.NextEvent is null)
        {
            state.TransferOffers.Clear();
            FinishSeason(state);
        }
    }

    private static void FinishSeason(CareerState state)
    {
        state.SeasonOver = true;

        foreach (var series in SeriesOf(state).Where(CareerRules.HasChampionship))
        {
            if (DriverStandings(state, series, state.Class).FirstOrDefault(s => s.IsPlayer) is not { } player)
            {
                continue;
            }

            var bonus = CareerRules.ChampionshipBonus(state.Class, player.Position);

            if (bonus > 0)
            {
                Book(state, LedgerKind.ChampionshipBonus, bonus, CareerCatalog.FindSeries(series).Name);
            }

            state.History.Add(new CareerSeasonRecord
            {
                Year = state.Year,
                Class = state.Class,
                Series = series,
                Position = player.Position,
                Points = player.Points,
                Wins = player.Wins,
                Bonus = bonus
            });

            if (player.Position <= CareerRules.PromotionPosition
                && CareerRules.NextClass(state.Class) is { } next
                && !state.EarnedClasses.Contains(next))
            {
                state.EarnedClasses.Add(next);
            }
        }
    }

    // ---------- Standings ----------

    /// <summary>
    /// Points belong to the driver and stay with them in a new team of the same class. The table shows the team they
    /// are in now, not the one they last raced for.
    /// </summary>
    public static List<CareerStanding> DriverStandings(CareerState state, string series, CareerClass cls)
    {
        var hired = Hired(state);
        var seats = Seats(state, Entries(state, series), hired).ToLookup(s => s.Driver.Name, s => s.Entry.Team, StringComparer.OrdinalIgnoreCase);

        return Standings(state, series, cls, r => r.Driver, playerOnly: true)
            .Select(s => s.IsPlayer || state.Teammates.Any(t => t.Name == s.Name) ? s with { Team = state.TeamName, IsTeam = true }
                : s.IsTeam ? s with { Team = seats[s.Name].FirstOrDefault() ?? string.Empty, IsTeam = false }
                : s)
            .ToList();
    }

    /// <summary>Points stay with the team they were scored for, whoever drives there now.</summary>
    public static List<CareerStanding> TeamStandings(CareerState state, string series, CareerClass cls)
        => Standings(state, series, cls, r => r.Team, playerOnly: false);

    private static List<CareerStanding> Standings(
        CareerState state, string series, CareerClass cls, Func<CareerResultRow, string> key, bool playerOnly)
    {
        return state.Events
            .Where(e => e.Series == series && e.Status != CareerEventStatus.Pending)
            .SelectMany(e => e.Results)
            .Where(r => r.Class == cls)
            .GroupBy(key)
            .Select(g => (
                Name: g.Key,
                Team: g.Last().Team,
                Points: g.Sum(r => r.Points),
                Wins: g.Count(r => r.ClassPosition == 1),
                Best: g.Min(r => r.ClassPosition),
                IsPlayer: playerOnly && g.Any(r => r.IsPlayer),
                IsTeam: g.Any(r => r.IsTeam)))
            .OrderByDescending(s => s.Points)
            .ThenByDescending(s => s.Wins)
            .ThenBy(s => s.Best)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .Select((s, index) => new CareerStanding(index + 1, s.Name, s.Team, s.Points, s.Wins, s.IsPlayer, s.IsTeam))
            .ToList();
    }
}
