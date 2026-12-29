using MulticlassRace.Models;
using MulticlassRace.Services.Career;

namespace MulticlassRace.Services.Starter;

/// <summary>One team of the preset with the names its class goes by, and its race drivers.</summary>
public sealed record StarterTeam(string Name, CareerClass Class, IReadOnlyList<CareerDriver> Drivers);

public sealed record StarterRoster(IReadOnlyList<StarterTeam> Teams, IReadOnlyList<CareerDriver> Reserves)
{
    public int DriverCount => Teams.Sum(t => t.Drivers.Count) + Reserves.Count;
}

/// <summary>
/// Turns the career's real entry lists into teams and drivers for the main menu. A driver is one car on the grid
/// there, and everybody who shares a real car joins its team, so every class has a full list to choose from. Nobody gets
/// a car: which ones are installed differs from player to player, so the user chooses them.
/// </summary>
public static class StarterPreset
{
    private static readonly string[] SeriesOrder = [CareerCatalog.Wec, CareerCatalog.Imsa, CareerCatalog.Elms, CareerCatalog.Alms];

    /// <summary>What a class may be called in a class setting.</summary>
    public static string[] ClassNames(CareerClass cls) => cls switch
    {
        CareerClass.Hypercar => ["Hypercar", "GTP"],
        CareerClass.Lmp2 => ["LMP2"],
        _ => ["GT3", "LMGT3", "GTD"]
    };

    public static StarterRoster Build()
    {
        var entries = SeriesOrder.SelectMany(key => CareerCatalog.FindSeries(key).Entries).ToList();

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var teams = new List<StarterTeam>();

        // A team has one class here, so one that races in several becomes a team per class. The top class keeps the name.
        var topClass = entries.GroupBy(e => e.Team, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Max(e => e.Class), StringComparer.OrdinalIgnoreCase);

        foreach (var group in entries.GroupBy(e => (Team: e.Team.ToUpperInvariant(), e.Class)))
        {
            var seats = new List<CareerDriver>();

            foreach (var entry in group)
            {
                // Who races in several series belongs to the first of them.
                seats.AddRange(entry.Drivers.Select(CareerCatalog.FindDriver).OfType<CareerDriver>().Where(d => names.Add(d.Name)));
            }

            if (seats.Count > 0)
            {
                var team = group.First().Team;
                teams.Add(new StarterTeam(topClass[team] == group.Key.Class ? team : $"{team} {ClassNames(group.Key.Class)[0]}", group.Key.Class, seats));
            }
        }

        // The free agents of the career's driver market.
        var reserves = CareerCatalog.Drivers.Where(d => names.Add(d.Name)).ToList();

        return new StarterRoster(teams, reserves);
    }
}
