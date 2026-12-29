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

        return roster;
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
