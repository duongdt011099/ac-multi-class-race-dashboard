using MulticlassRace.Models;
using MulticlassRace.Services.Localization;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>What happens to drivers between teams: renewals, loans both ways, and offers of other teams.</summary>
public static partial class CareerEngine
{
    private static int RacesLeft(CareerState state) => state.Events.Count(e => e.Status == CareerEventStatus.Pending && !e.Skipped);

    /// <summary>
    /// Seats a driver can be signed for. During the season a seat waits for its driver who is out on loan; after it,
    /// only those with a contract for the next season keep theirs.
    /// </summary>
    public static int FreeSeats(CareerState state) => TeamSeats(state) - (state.SeasonOver
        ? state.Teammates.Count(t => t.Extended)
        : state.Teammates.Count + state.Away.Count(a => a.Contract is not null));

    // ---------- Renewals ----------

    /// <summary>A driver who has outgrown the team does not sign again.</summary>
    public static bool WantsToStay(CareerState state, CareerTeammate mate)
        => state.Reputation >= CareerRules.ReputationNeeded(WholeRating(state, mate.Name));

    public static long RenewalFee(CareerState state, CareerTeammate mate) => CareerRules.RenewalFee(WholeRating(state, mate.Name));

    /// <summary>Keeps a driver for the next season, on the same salary.</summary>
    public static void Extend(CareerState state, string name)
    {
        if (!state.SeasonOver || state.Teammates.FirstOrDefault(t => t.Name == name) is not { Extended: false } mate || !WantsToStay(state, mate))
        {
            throw new InvalidOperationException(AppText.Get("career.err.extend", name));
        }

        if (FreeSeats(state) <= 0)
        {
            throw new InvalidOperationException(AppText.Get("career.err.seatsTaken"));
        }

        var fee = RenewalFee(state, mate);
        RequireMoney(state, fee);
        mate.Extended = true;
        Book(state, LedgerKind.SigningFee, -fee, name);
    }

    /// <summary>Everyone who would stay and has no new contract yet, the best first, as far as seats and money go.</summary>
    public static List<CareerTeammate> Renewable(CareerState state)
    {
        var picks = new List<CareerTeammate>();
        var money = state.Money;

        foreach (var mate in state.Teammates.Where(t => !t.Extended && WantsToStay(state, t)).OrderByDescending(t => RatingOf(state, t.Name)))
        {
            if (picks.Count < FreeSeats(state) && RenewalFee(state, mate) is var fee && fee <= money)
            {
                picks.Add(mate);
                money -= fee;
            }
        }

        return picks;
    }

    // ---------- Loans to the player's team ----------

    /// <summary>The team that can lend a driver; null for one without a team or already on the move.</summary>
    public static string? LoanTeam(CareerState state, string name)
        => Hired(state).Contains(name) ? null
            : SeriesOf(state).SelectMany(s => Entries(state, s)).FirstOrDefault(e => e.Drivers.Contains(name, StringComparer.OrdinalIgnoreCase))?.Team;

    /// <summary>The longest loan possible now; 0 when every seat is taken or the season is over.</summary>
    public static int MaxLoanRaces(CareerState state)
    {
        if (state.SeasonOver || state.Teammates.Count >= TeamSeats(state))
        {
            return 0;
        }

        var most = Math.Min(CareerRules.MaxLoanRaces, RacesLeft(state));

        // The seat of a driver on loan must be free again when they return.
        return FreeSeats(state) > 0 ? most : Math.Min(most, state.Away.Where(a => a.Contract is not null).Min(a => a.RacesLeft ?? most));
    }

    /// <summary>A loaned driver looks at the team like one who signs, but the money goes to their own team.</summary>
    public static bool AcceptsLoan(CareerState state, CareerDriver driver)
        => Demands(state, driver) is { ReputationMet: true, ConditionMet: true };

    public static void BorrowDriver(CareerState state, string name, int races)
    {
        var driver = FindDriver(state, name)
            ?? throw new InvalidOperationException(AppText.Get("career.err.driverUnknown"));

        if (LoanTeam(state, name) is not { } team || !AcceptsLoan(state, driver) || races < 1 || races > MaxLoanRaces(state))
        {
            throw new InvalidOperationException(AppText.Get("career.err.loan", name));
        }

        var fee = CareerRules.LoanFee(driver.Rating, races);
        RequireMoney(state, fee);
        state.Teammates.Add(new CareerTeammate { Name = driver.Name, Salary = CareerRules.Salary(driver.Rating), LoanFrom = team, LoanRaces = races });
        SeatEveryone(state);
        FillSeats(state);
        Book(state, LedgerKind.LoanFee, -fee, driver.Name);
    }

    // ---------- Offers of other teams ----------

    /// <summary>Other teams may ask for one of the player's drivers, more often near the end of the season.</summary>
    private static void ReceiveOffers(CareerState state, Random random, double? chance = null)
    {
        var left = RacesLeft(state);
        var likely = chance ?? (left <= 3 ? CareerRules.LateOfferChance : CareerRules.OfferChance);

        foreach (var mate in state.Teammates.Where(t => t.LoanFrom is null))
        {
            if (left == 0 || state.TransferOffers.Any(o => o.Driver == mate.Name) || random.NextDouble() >= likely)
            {
                continue;
            }

            var rating = WholeRating(state, mate.Name);
            var teams = SeriesOf(state)
                .SelectMany(s => Seats(state, Entries(state, s).Where(e => e.Class == state.Class), Hired(state)))
                .Where(s => s.Entry.Team != state.TeamName && !s.Entry.Drivers.Contains(mate.Name, StringComparer.OrdinalIgnoreCase)
                    && state.Away.All(a => a.Team != s.Entry.Team))
                .OrderBy(s => s.Crew[0].Rating)
                .ToList();

            if (teams.Count == 0)
            {
                continue;
            }

            // A team asks for a driver who is about as good as its own or better; otherwise one of the weakest does.
            var stronger = teams.Where(t => t.Crew[0].Rating <= rating + 2).ToList();
            var buyer = stronger.Count > 0 ? stronger[random.Next(stronger.Count)] : teams[random.Next(Math.Min(5, teams.Count))];
            var races = left >= 3 && random.NextDouble() < 0.5 ? random.Next(2, Math.Min(CareerRules.MaxLoanRaces, left) + 1) : (int?)null;

            state.TransferOffers.Add(new CareerTransferOffer
            {
                Driver = mate.Name,
                Team = buyer.Entry.Team,
                Races = races,
                Fee = CareerRules.Round(BidValue(rating, races) * (0.8 + random.NextDouble() * 0.6)),
                Expires = state.Today.AddDays(CareerRules.OfferDays)
            });
        }
    }

    /// <summary>What a driver is worth to a team that buys or borrows them.</summary>
    private static long BidValue(int rating, int? races) => races is { } n ? CareerRules.LoanFee(rating, n) : CareerRules.SigningFee(rating, 1);

    /// <summary>
    /// Asks a team for more than it offered. Up to its secret limit it agrees; above it the team raises its offer
    /// halfway to that limit, until it has been asked too often. It leaves at once when the price is far too high.
    /// </summary>
    public static CareerBidReply AskMore(CareerState state, Guid offerId, long price, Random random)
    {
        if (state.TransferOffers.FirstOrDefault(o => o.Id == offerId) is not { AsksLeft: > 0 } offer || price <= offer.Fee)
        {
            throw new InvalidOperationException(AppText.Get("career.err.offerGone"));
        }

        var limit = offer.Limit ??= CareerRules.BidLimit(offer.Fee, BidValue(WholeRating(state, offer.Driver), offer.Races), random.NextDouble());

        if (price <= limit)
        {
            offer.Fee = price;
            offer.AsksLeft = 0;
            return CareerBidReply.Agreed;
        }

        if (--offer.AsksLeft == 0 || price > limit * CareerRules.BidWalkAway)
        {
            state.TransferOffers.Remove(offer);
            return CareerBidReply.Withdrawn;
        }

        offer.Fee = Math.Max(offer.Fee, CareerRules.RoundPay((offer.Fee + limit) / 2.0));
        return CareerBidReply.Raised;
    }

    public static void AcceptOffer(CareerState state, Guid offerId)
    {
        if (state.TransferOffers.FirstOrDefault(o => o.Id == offerId) is not { } offer
            || state.Teammates.FirstOrDefault(t => t.Name == offer.Driver) is not { LoanFrom: null } mate)
        {
            throw new InvalidOperationException(AppText.Get("career.err.offerGone"));
        }

        Release(state, mate.Name);
        state.Away.Add(new CareerAwayDriver
        {
            Name = mate.Name,
            Team = offer.Team,
            RacesLeft = offer.Races is { } races ? Math.Max(1, Math.Min(races, RacesLeft(state))) : null,
            Contract = offer.Races is null ? null : mate
        });
        FillSeats(state);
        Book(state, offer.Races is null ? LedgerKind.DriverSale : LedgerKind.LoanIncome, offer.Fee, mate.Name);
    }

    public static void RejectOffer(CareerState state, Guid offerId) => state.TransferOffers.RemoveAll(o => o.Id == offerId);

    // ---------- The end of a loan ----------

    /// <summary>Counts a race down on every loan. All of them end with the season at the latest.</summary>
    private static List<CareerLoanEnd> EndLoans(CareerState state, bool all)
    {
        var ended = new List<CareerLoanEnd>();

        // The borrowed drivers go first, so the seats are free for those who return.
        foreach (var guest in state.Teammates.Where(t => t.LoanFrom is not null).ToList())
        {
            if (--guest.LoanRaces <= 0 || all)
            {
                ended.Add(new CareerLoanEnd(guest.Name, guest.LoanFrom!, ToPlayer: false));
                Release(state, guest.Name);
            }
        }

        foreach (var away in state.Away.Where(a => a.Contract is not null).ToList())
        {
            if (--away.RacesLeft <= 0 || all)
            {
                ended.Add(new CareerLoanEnd(away.Name, away.Team, ToPlayer: true));
                state.Away.Remove(away);
                state.Teammates.Add(away.Contract!);
            }
        }

        SeatEveryone(state);

        FillSeats(state);

        return ended;
    }

    private static int WholeRating(CareerState state, string name) => (int)RatingOf(state, name);
}
