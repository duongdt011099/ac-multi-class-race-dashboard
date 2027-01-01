using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>Three drivers share every car: who sits where, who is missing, and the upgrade of careers from before that.</summary>
public static partial class CareerEngine
{
    // ---------- The team's cars ----------

    /// <summary>Drivers the team can have under contract: a full crew for each car, one of them being the player.</summary>
    public static int TeamSeats(CareerState state) => state.Garage.Count * CareerRules.CrewSize - 1;

    /// <summary>Seats of a car next to the player's own.</summary>
    private static int SeatsOf(int car) => car == 0 ? CareerRules.CrewSize - 1 : CareerRules.CrewSize;

    /// <summary>The signed drivers of a car. The player, in the first one, is not among them.</summary>
    public static List<CareerTeammate> CrewOf(CareerState state, int car) => state.Teammates.Where(t => t.Car == car).ToList();

    /// <summary>Gives everyone without a valid seat one in the car with the fewest drivers.</summary>
    private static void SeatEveryone(CareerState state)
    {
        var taken = new int[state.Garage.Count];

        foreach (var mate in state.Teammates)
        {
            if (mate.Car is { } car && car >= 0 && car < taken.Length && taken[car] < SeatsOf(car))
            {
                taken[car]++;
            }
            else
            {
                mate.Car = null;
            }
        }

        foreach (var mate in state.Teammates.Where(t => t.Car is null))
        {
            var free = Enumerable.Range(0, taken.Length).Where(c => taken[c] < SeatsOf(c)).ToList();

            if (free.Count == 0)
            {
                return;
            }

            var car = free.MaxBy(c => SeatsOf(c) - taken[c]);
            mate.Car = car;
            taken[car]++;
        }
    }

    /// <summary>Moves a driver to another car. When that one is full, its last driver takes the seat left behind.</summary>
    public static void MoveDriver(CareerState state, string name, int car)
    {
        if (state.Teammates.FirstOrDefault(t => t.Name == name) is not { } mate || mate.Car == car || car < 0 || car >= state.Garage.Count)
        {
            return;
        }

        var crew = CrewOf(state, car);

        if (crew.Count >= SeatsOf(car))
        {
            crew[^1].Car = mate.Car;
        }

        mate.Car = car;
    }

    /// <summary>
    /// Drivers a car still needs before it can race; a driver out on loan keeps their seat. A car without any driver
    /// may stay at home, but not the player's own, and not while an upgraded career still has free contracts.
    /// </summary>
    public static int MissingDrivers(CareerState state, int car)
    {
        var drivers = CrewOf(state, car).Count + state.Away.Count(a => a.Contract?.Car == car);

        return drivers == 0 && car > 0 && state.FreeSignings == 0 ? 0 : Math.Max(0, SeatsOf(car) - drivers);
    }

    public static int MissingDrivers(CareerState state) => Enumerable.Range(0, state.Garage.Count).Sum(car => MissingDrivers(state, car));

    /// <summary>The next race waits for the crews, unless nobody would sign: then those who are there race alone.</summary>
    public static bool NeedsDrivers(CareerState state) => MissingDrivers(state) > 0 && Signable(state).Any();

    // ---------- Signing ----------

    /// <summary>What a contract costs now. The first ones of an upgraded career are free.</summary>
    public static long SigningFee(CareerState state, int rating, int seasons)
        => state.FreeSignings > 0 ? 0 : CareerRules.SigningFee(rating, seasons);

    private static IEnumerable<CareerDriver> Signable(CareerState state)
    {
        var hired = Hired(state);

        return DriversOf(state).Where(d => !hired.Contains(d.Name) && Demands(state, d).Met && TalkWith(state, d.Name).OffersLeft > 0);
    }

    /// <summary>
    /// Drivers for every open seat: the ones closest to the player's level who would sign, for at most a quarter of the
    /// team's money together.
    /// </summary>
    public static List<CareerDriver> SuggestCrew(CareerState state)
    {
        var seats = FreeSeats(state);

        if (seats <= 0)
        {
            return [];
        }

        var share = state.Money / 4 / seats;

        return Signable(state)
            .Where(d => SigningFee(state, d.Rating, CareerRules.MaxContractSeasons) <= share)
            .OrderBy(d => Math.Abs(d.Rating - state.Rating - 4))
            .ThenBy(d => d.Name, StringComparer.Ordinal)
            .Take(seats)
            .ToList();
    }

    /// <summary>Signs several drivers at once, each on the asking price.</summary>
    public static void SignCrew(CareerState state, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            Hire(state, name, CareerRules.MaxContractSeasons);
        }
    }

    // ---------- Careers from before the crews ----------

    /// <summary>
    /// Brings an older career up to date: its drivers keep their cars, salaries drop to today's level, every open seat
    /// can be filled for free, and the finished races show the real crews of the rivals. The player's own past results
    /// stay as they were driven. Gives the same outcome every time until the career is saved.
    /// </summary>
    public static void UpgradeCrews(CareerState state)
    {
        if (state.HasCrews)
        {
            return;
        }

        state.HasCrews = true;

        for (var i = 0; i < state.Teammates.Count; i++)
        {
            state.Teammates[i].Car = i + 1;
        }

        foreach (var contract in state.Teammates.Concat(state.Away.Select(a => a.Contract).OfType<CareerTeammate>()))
        {
            contract.Salary = CareerRules.RoundPay(contract.Salary * CareerRules.CrewPay);
        }

        if (state.Roster is { } roster)
        {
            CareerRosterBuilder.CompleteCrews(roster, [state.DriverName, .. Hired(state)]);
        }

        SeatEveryone(state);
        FillSeats(state);
        state.FreeSignings = Math.Max(0, FreeSeats(state));

        foreach (var ev in state.Events)
        {
            FillCrews(state, ev);
        }
    }

    /// <summary>Adds the crews of the entry list to the rivals of a finished race. Nobody appears in two cars.</summary>
    private static void FillCrews(CareerState state, CareerEvent ev)
    {
        var rows = ev.Results.Concat(ev.QualifyingResults).Where(r => !r.IsTeam && r.Crew.Count == 0).ToList();

        if (rows.Count == 0)
        {
            return;
        }

        var used = ev.Results.Concat(ev.QualifyingResults).Select(r => r.Driver)
            .Concat(state.Teammates.Select(t => t.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entries = Entries(state, ev.Series).ToList();
        var seated = entries.SelectMany(e => e.Drivers).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The car's own entry first; someone who stood in for a hired driver gets what is left of the team.
        foreach (var car in rows.GroupBy(r => r.Driver, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => entries.Any(e => e.Team == g.First().Team && e.Drivers.Contains(g.Key, StringComparer.OrdinalIgnoreCase)))
            .ToList())
        {
            var team = entries.Where(e => e.Team == car.First().Team && e.Class == car.First().Class).ToList();
            var entry = team.FirstOrDefault(e => e.Drivers.Contains(car.Key, StringComparer.OrdinalIgnoreCase))
                ?? team.FirstOrDefault(e => !e.Drivers.Any(used.Contains))
                ?? team.FirstOrDefault();
            var crew = new List<string> { car.Key };

            // A driver who is with the player now, or was in another car, is replaced by the closest one without a seat.
            var level = FindDriver(state, car.Key)?.Rating ?? 0;
            var reserves = DriversOf(state).Where(d => !seated.Contains(d.Name))
                .OrderBy(d => Math.Abs(d.Rating - level)).ThenBy(d => d.Name, StringComparer.Ordinal).Select(d => d.Name);

            foreach (var name in (entry?.Drivers ?? []).Concat(reserves))
            {
                if (crew.Count < CareerRules.CrewSize && used.Add(name))
                {
                    crew.Add(name);
                }
            }

            if (entry is not null)
            {
                entries.Remove(entry);
            }

            foreach (var row in car)
            {
                row.Crew = [.. crew];
            }
        }
    }
}
