using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>Copies the main menu's teams and drivers into a career, which keeps them as they are now.</summary>
public static class CareerRosterBuilder
{
    /// <summary>Strength of a driver who has none set: a solid club racer.</summary>
    private const int DefaultRating = 72;

    public static CareerRoster Build(IEnumerable<DriverModel> drivers)
    {
        var roster = new CareerRoster();

        // Results are matched by name, so a second driver with the same one stays out.
        foreach (var driver in drivers.Where(d => !d.IsHuman).DistinctBy(d => d.DriverName.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var name = driver.DriverName.Trim();
            roster.Drivers.Add(new CareerDriver(name, driver.Nationality, RatingOf(driver)));

            if (driver.TeamName is not { } team || ClassOf(driver.ClassTags) is not { } cls)
            {
                continue;
            }

            // The model is chosen when the career knows which cars are installed.
            roster.Entries.Add(new CareerEntry(cls, string.Empty, team.Trim(), string.Empty, [name]));

            if (driver.HasCar)
            {
                roster.Cars[name] = driver.Car;
                roster.CarNames[driver.Car] = string.IsNullOrWhiteSpace(driver.CarDisplayName) ? driver.Car : driver.CarDisplayName;

                if (!string.IsNullOrWhiteSpace(driver.Skin))
                {
                    roster.Skins[name] = driver.Skin;
                }
            }
        }

        CompleteCrews(roster, []);

        return roster;
    }

    private static readonly string[] FirstNames =
    [
        "Aaron", "Bruno", "Casper", "Dario", "Emil", "Felix", "Gabriel", "Hugo", "Ivan", "Jules", "Kasper", "Leon",
        "Marco", "Nils", "Oscar", "Pablo", "Quentin", "Rafael", "Simon", "Tobias", "Ulrik", "Victor", "Walter", "Yannick"
    ];

    private static readonly (string Name, string Country)[] LastNames =
    [
        ("Aldermann", "DEU"), ("Bellucci", "ITA"), ("Carvalho", "PRT"), ("Delacroix", "FRA"), ("Ekstrand", "SWE"), ("Ferreira", "BRA"),
        ("Grantham", "GBR"), ("Hartvig", "DNK"), ("Ibarra", "ESP"), ("Jansen", "NLD"), ("Kowalczyk", "POL"), ("Lindholm", "FIN"),
        ("Marchetti", "ITA"), ("Novak", "CZE"), ("Oakley", "USA"), ("Peeters", "BEL"), ("Rosberger", "AUT"), ("Sandoval", "MEX"),
        ("Thornbury", "AUS"), ("Vasseur", "FRA"), ("Whitlock", "GBR"), ("Zeller", "CHE")
    ];

    /// <summary>Amateurs without a team, so a new team finds enough drivers for its own cars.</summary>
    private const int FreeAgents = 12;

    /// <summary>
    /// The user gives every driver a car of their own. Made-up drivers share it with them; they are the same ones every
    /// time for the same roster.
    /// </summary>
    public static void CompleteCrews(CareerRoster roster, IEnumerable<string> takenNames)
    {
        var used = roster.Drivers.Concat(roster.CoDrivers).Select(d => d.Name).Concat(takenNames).ToHashSet(StringComparer.OrdinalIgnoreCase);

        CareerDriver Invent(string seed, int rating)
        {
            for (var n = CareerRules.Seed(seed); ; n += 7)
            {
                var (last, country) = LastNames[n / 24 % LastNames.Length];
                var name = $"{FirstNames[n % 24]} {last}";

                if (used.Add(name))
                {
                    var driver = new CareerDriver(name, Countries.GetNameByCode(country), Math.Clamp(rating, 55, 95));
                    roster.CoDrivers.Add(driver);

                    return driver;
                }
            }
        }

        roster.Entries = roster.Entries.Select(entry =>
        {
            var level = roster.Find(entry.Drivers[0])?.Rating ?? DefaultRating;
            var crew = entry.Drivers.ToList();

            while (crew.Count < CareerRules.CrewSize)
            {
                var seed = $"{entry.Drivers[0]} {crew.Count}";
                crew.Add(Invent(seed, level - (int)(CareerRules.Seed(seed) % 9)).Name);
            }

            return entry with { Drivers = [.. crew] };
        }).ToList();

        for (var i = 0; i < FreeAgents && roster.Entries.Count > 0; i++)
        {
            Invent("free agent " + i, 60 + i * 5 % 10);
        }
    }

    /// <summary>The reverse of <see cref="CareerRules.AiLevel"/>, at the level a new career starts with.</summary>
    private static int RatingOf(DriverModel driver)
        => driver.StrengthRange is { } strength
            ? (int)Math.Round(Math.Clamp(99 - (new CareerSettings().AiLevel - (strength.Min + (strength.StoredMax ?? strength.Min)) / 2.0) / 0.35, 50, 99))
            : DefaultRating;

    /// <summary>The career class of a team, from the names its classes go by; null when none is known.</summary>
    private static CareerClass? ClassOf(IEnumerable<ClassTagModel> tags)
        => tags.OrderBy(t => t.Order).Select(t => ClassOf(t.ItemName)).FirstOrDefault(c => c is not null);

    private static CareerClass? ClassOf(string name)
    {
        bool Has(params string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

        return Has("hyper", "gtp", "lmh", "lmdh", "lmp1", "dpi") ? CareerClass.Hypercar
            : Has("lmp2", "prototype") ? CareerClass.Lmp2
            : Has("gt3", "gtd", "gte") || name.Trim().Equals("GT", StringComparison.OrdinalIgnoreCase) ? CareerClass.Gt3
            : null;
    }
}
