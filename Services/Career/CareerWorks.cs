using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>Everything the team waits for: parts on their way, parts being built, facilities under construction, and what the facilities do every week.</summary>
public static partial class CareerEngine
{
    private const int NoticeLimit = 40;

    // ---------- Parts ----------

    public static CareerPartOrder? OrderOf(CareerState state, CarPart part) => state.Orders.FirstOrDefault(o => o.Part == part);

    /// <summary>
    /// Orders a standard part from the supplier, which ships it, or has the team's own workshop build a better one. It is
    /// paid now and fitted to the player's car on the day it is ready.
    /// </summary>
    public static CareerPartOrder OrderPart(CareerState state, CarPart part, PartSource source, EngineSpec spec = EngineSpec.Standard, int level = 0)
    {
        if (OrderOf(state, part) is not null)
        {
            throw new InvalidOperationException(AppText.Get("career.err.ordered"));
        }

        var workshop = LevelOf(state, CareerFacility.Workshop);

        if (source == PartSource.Supplier)
        {
            level = 0;
        }
        else if (level < 1 || level > workshop)
        {
            throw new InvalidOperationException(AppText.Get("career.err.workshopLevel"));
        }
        else if (FreeBenches(state) <= 0)
        {
            throw new InvalidOperationException(AppText.Get("career.err.workshopBusy"));
        }

        var price = CareerRules.PartPrice(state.Class, part, spec, level);
        RequireMoney(state, price);

        var days = source == PartSource.Supplier
            ? CareerRules.ShippingDays(part, LevelOf(state, CareerFacility.Logistics))
            : CareerRules.BuildDays(part, level, workshop);
        var order = new CareerPartOrder
        {
            Part = part,
            Spec = spec,
            Level = level,
            Source = source,
            Price = price,
            Ordered = state.Today,
            Ships = state.Today.AddDays(source == PartSource.Supplier ? CareerRules.PackingDays(days) : days),
            Arrives = state.Today.AddDays(days)
        };

        state.Orders.Add(order);
        Book(state, LedgerKind.Part, -price, part.ToString());

        return order;
    }

    /// <summary>Parts the workshop can still take on now.</summary>
    public static int FreeBenches(CareerState state)
        => CareerRules.Benches(LevelOf(state, CareerFacility.Workshop)) - state.Orders.Count(o => o.Source == PartSource.Workshop);

    private static void Fit(CareerState state, CareerPartOrder order)
    {
        var car = state.Garage[0];
        var before = CareerFormat.Condition(car.Wear.GetValueOrDefault(order.Part));
        car.Wear[order.Part] = 0;
        car.Levels[order.Part] = order.Level;

        if (order.Part == CarPart.Engine)
        {
            car.EngineSpec = order.Spec;
        }

        Notify(state, new CareerNotice { Kind = CareerNoticeKind.PartFitted, Date = order.Arrives, Part = order.Part, Level = order.Level, Before = before });
    }

    /// <summary>A car of a new class takes none of the parts that are still on their way: their price is paid back.</summary>
    private static void CancelOrders(CareerState state)
    {
        foreach (var order in state.Orders)
        {
            Book(state, LedgerKind.Part, order.Price, order.Part.ToString());
        }

        state.Orders.Clear();
    }

    // ---------- Automatic repairs ----------

    /// <summary>
    /// What the crew would repair now of <paramref name="parts"/>, the worst part first and as far as the money goes. A part whose replacement
    /// arrives before the next race is left alone, and after the last race nothing is repaired: the team may move up to
    /// another class, with other cars.
    /// </summary>
    public static List<CareerRepair> PlanRepairs(CareerState state, IReadOnlySet<CarPart> parts, CareerEvent? finished = null)
    {
        var repairs = new List<CareerRepair>();

        if (state.Events.FirstOrDefault(e => e.Status == CareerEventStatus.Pending && e != finished) is not { } next)
        {
            return repairs;
        }

        var money = state.Money;

        foreach (var (part, wear) in state.Garage[0].Wear.Where(w => w.Value >= CareerRules.AutoRepairFrom && parts.Contains(w.Key)).OrderByDescending(w => w.Value))
        {
            // A broken part costs no more than the team has, so what the parts before it took counts, too.
            var price = wear >= 100 ? Math.Min(CareerRules.RepairPrice(state, part), money) : CareerRules.RepairPrice(state, part);

            if (price > money || OrderOf(state, part) is { } order && order.Arrives <= next.Date)
            {
                continue;
            }

            money -= price;
            repairs.Add(new CareerRepair(part, price));
        }

        return repairs;
    }

    public static void SetAutoRepair(CareerState state, CarPart part, bool on)
    {
        if (on)
        {
            state.AutoRepairs.Add(part);
        }
        else
        {
            state.AutoRepairs.Remove(part);
        }

        RepairAutomatically(state);
    }

    private static void RepairAutomatically(CareerState state, CareerEvent? finished = null, CareerRaceReport? report = null)
    {
        foreach (var (part, price) in PlanRepairs(state, state.AutoRepairs, finished))
        {
            var before = CareerFormat.Condition(state.Garage[0].Wear[part]);
            RepairPart(state, part);
            report?.Repaired.Add(new CareerRepair(part, price));
            Notify(state, new CareerNotice
            {
                Kind = CareerNoticeKind.PartRepaired,
                Date = state.Today,
                Part = part,
                Before = before,
                Level = CareerFormat.Condition(CareerRules.RepairedWear),
                Price = price
            });
        }
    }

    // ---------- Facilities ----------

    /// <summary>0 when it has not been built yet.</summary>
    public static int LevelOf(CareerState state, CareerFacility facility) => state.Facilities.GetValueOrDefault(facility);

    public static CareerProject? ProjectOf(CareerState state, CareerFacility facility) => state.Projects.FirstOrDefault(p => p.Facility == facility);

    /// <summary>Starts building a facility, or its next level. It keeps working at its old level meanwhile.</summary>
    public static void Build(CareerState state, CareerFacility facility)
    {
        var level = LevelOf(state, facility) + 1;

        if (ProjectOf(state, facility) is not null)
        {
            throw new InvalidOperationException(AppText.Get("career.err.building"));
        }

        if (level > CareerRules.MaxFacilityLevel)
        {
            throw new InvalidOperationException(AppText.Get("career.err.maxLevel"));
        }

        var price = CareerRules.FacilityPrice(state.Class, facility, level);
        RequireMoney(state, price);
        state.Projects.Add(new CareerProject
        {
            Facility = facility,
            Level = level,
            Started = state.Today,
            Ready = state.Today.AddDays(CareerRules.ConstructionDays(level))
        });
        Book(state, LedgerKind.Facility, -price, facility.ToString());
    }

    /// <summary>What all facilities cost every Monday.</summary>
    public static long WeeklyUpkeep(CareerState state) => CareerRules.Upkeep(state.Class, state.Facilities.Values.Sum());

    // ---------- Time ----------

    /// <summary>Hands over everything that is ready by today.</summary>
    private static void Deliver(CareerState state)
    {
        foreach (var order in state.Orders.Where(o => o.Arrives <= state.Today).OrderBy(o => o.Arrives).ToList())
        {
            state.Orders.Remove(order);
            Fit(state, order);
        }

        foreach (var project in state.Projects.Where(p => p.Ready <= state.Today).OrderBy(p => p.Ready).ToList())
        {
            state.Projects.Remove(project);
            state.Facilities[project.Facility] = project.Level;
            Notify(state, new CareerNotice { Kind = CareerNoticeKind.FacilityReady, Date = project.Ready, Facility = project.Facility, Level = project.Level });
        }
    }

    /// <summary>Every Monday: the facilities cost their upkeep, the marketing team spreads the word and the teammates train.</summary>
    private static void RunFacilities(CareerState state)
    {
        Pay(state, LedgerKind.Upkeep, WeeklyUpkeep(state), null);

        state.Publicity += CareerRules.WeeklyReputation(LevelOf(state, CareerFacility.Marketing));

        // A hair of tolerance: ten weeks of 0.1 have to make one point.
        if (state.Publicity >= 1 - 1e-6)
        {
            state.Publicity = Math.Max(0, state.Publicity - 1);
            state.Reputation = Math.Min(100, state.Reputation + 1);
        }

        // A borrowed driver trains with their own team.
        foreach (var mate in state.Teammates.Where(t => t.LoanFrom is null))
        {
            var rating = RatingOf(state, mate.Name);
            var gain = CareerRules.WeeklyTraining(LevelOf(state, CareerFacility.Training), rating, state.Training.GetValueOrDefault(mate.Name));

            if (gain <= 0)
            {
                continue;
            }

            state.Training[mate.Name] = state.Training.GetValueOrDefault(mate.Name) + gain;

            if (Math.Floor(rating + gain) > Math.Floor(rating))
            {
                Notify(state, new CareerNotice { Kind = CareerNoticeKind.DriverImproved, Date = state.Today, Driver = mate.Name, Level = (int)Math.Floor(rating + gain) });
            }
        }
    }

    // ---------- Training ----------

    /// <summary>A driver as good as they are in this career: what they learned in the training centre stays with them.</summary>
    public static CareerDriver? FindDriver(CareerState state, string name)
        => FindDriver(state.Roster, name) is { } driver ? Trained(state, driver) : null;

    private static CareerDriver Trained(CareerState state, CareerDriver driver)
        => state.Training.TryGetValue(driver.Name, out var gained) ? driver with { Rating = (int)Math.Floor(driver.Rating + gained + 1e-6) } : driver;

    /// <summary>The exact rating, with the part of a point a driver is working on.</summary>
    public static double RatingOf(CareerState state, string name)
        => (FindDriver(state.Roster, name)?.Rating ?? 60) + state.Training.GetValueOrDefault(name);

    // ---------- Wear warnings and notices ----------

    /// <summary>
    /// Parts of the player's car that need attention and are not being replaced yet, the worst first. A part with
    /// automatic repairs only counts when the crew could not repair it.
    /// </summary>
    public static List<CarPart> WornParts(CareerState state) => state.Garage[0].Wear
        .Where(w => w.Value >= (state.AutoRepairs.Contains(w.Key) ? CareerRules.AutoRepairFrom : CareerRules.WornFrom) && OrderOf(state, w.Key) is null)
        .OrderByDescending(w => w.Value)
        .Select(w => w.Key)
        .ToList();

    /// <summary>After every race: each part that is worn is reported again until something is done about it.</summary>
    private static void WarnAboutWear(CareerState state, CareerRaceReport report)
    {
        foreach (var part in WornParts(state))
        {
            var wear = state.Garage[0].Wear[part];
            report.Worn.Add(new CareerWornPart(part, wear));
            Notify(state, new CareerNotice
            {
                Kind = wear >= 100 ? CareerNoticeKind.PartBroken : wear >= CareerRules.FailureFrom ? CareerNoticeKind.PartCritical : CareerNoticeKind.PartWorn,
                Date = state.Today,
                Part = part,
                Level = CareerFormat.Condition(wear)
            });
        }
    }

    private static void Notify(CareerState state, CareerNotice notice)
    {
        state.Notices.Insert(0, notice);

        if (state.Notices.Count > NoticeLimit)
        {
            state.Notices.RemoveRange(NoticeLimit, state.Notices.Count - NoticeLimit);
        }
    }
}
