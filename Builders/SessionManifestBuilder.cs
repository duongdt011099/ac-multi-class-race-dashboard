using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MulticlassRace.Models;
using MulticlassRace.Services.Preferences;
using MulticlassRace.Services.Races;

namespace MulticlassRace.Builders;

/// <summary>One of the drivers who share a car. <paramref name="Photo"/> is a full path to a picture on this computer,
/// <paramref name="Level"/> the AI strength (AI_LEVEL), <paramref name="Nation"/> a code as in race.ini, or empty.</summary>
public sealed record SessionDriver(string Name, string Photo, int Level, string Nation);

/// <summary>
/// The drivers of the shared cars by grid index, the one who starts first, and how long one of them may stay in the car.
/// Null when the race is too short for driver changes.
/// </summary>
public sealed record SessionCrews(IReadOnlyDictionary<int, IReadOnlyList<SessionDriver>> Cars, int? MaxStintMinutes);

/// <summary>
/// Builds the session file the Lua app reads instead of detecting classes from car tags. It lists the
/// cars of race.ini by grid index (CAR_n) with the class each belongs to in the race's class setting.
/// Contract with assetto-corsa-app/Multi_Class/src/classes/session_file.lua.
/// </summary>
public static class SessionManifestBuilder
{
    public const string FileName = "mcr_session.json";

    public const int Version = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// The language the in-game app shows its texts and banners in: the dashboard's own, which is the UI
    /// culture of the page that starts the session. The app falls back to English for a code it lacks.
    /// </summary>
    private static string Language => SupportedLanguages.Resolve(CultureInfo.CurrentUICulture).Code;

    /// <param name="human">Grid index 0; null when the race has no human driver.</param>
    /// <param name="opponents">Grid indexes 1..n, in the order they are written to race.ini.</param>
    public static string Build(Race race, SessionType sessionType, Driver? human, IReadOnlyList<Driver> opponents)
    {
        var classes = (race.ClassSetting?.Items ?? Array.Empty<ClassSettingItem>())
            .OrderBy(i => i.Order)
            .Select((i, index) => new { name = i.Name.Trim(), order = index, color = i.Color })
            .ToList();

        var cars = new List<object>();

        if (human is not null)
        {
            cars.Add(CarEntry(0, race, human));
        }

        for (var i = 0; i < opponents.Count; i++)
        {
            cars.Add(CarEntry(i + 1, race, opponents[i]));
        }

        return JsonSerializer.Serialize(new
        {
            version = Version,
            raceId = race.RaceId,
            sessionType = sessionType.ToString().ToLowerInvariant(),
            language = Language,
            createdUtc = DateTimeOffset.UtcNow,
            classes,
            cars
        }, JsonOptions);
    }

    /// <summary>
    /// The session file of a quick race. The classes are the grid's own columns, so there is no race or
    /// class setting behind it.
    /// </summary>
    /// <param name="classes">The columns that have a car, in grid order.</param>
    /// <param name="cars">Grid index 0 is the human; the rest follow in start order.</param>
    /// <param name="crews">
    /// Who shares the cars, in a career race; null in any other. It marks the file as a career session, the only kind
    /// the Lua app runs driver changes in.
    /// </param>
    public static string BuildQuickRace(
        IReadOnlyList<(string Name, string Color)> classes,
        IReadOnlyList<ViewModels.QuickRaceLaunchCar> cars,
        SessionType sessionType = SessionType.Race,
        SessionCrews? crews = null)
    {
        return JsonSerializer.Serialize(new
        {
            version = Version,
            quickRace = true,
            career = crews is null ? (bool?)null : true,
            sessionType = sessionType.ToString().ToLowerInvariant(),
            language = Language,
            createdUtc = DateTimeOffset.UtcNow,
            classes = classes.Select((c, index) => new { name = c.Name.Trim(), order = index, color = c.Color }).ToList(),
            cars = cars.Select(c => new
            {
                index = c.Index,
                carId = c.Car.Trim(),
                driverName = c.DriverName.Trim(),
                team = c.TeamName ?? string.Empty,
                @class = c.ClassName.Trim()
            }).ToList(),
            maxStintMinutes = crews?.MaxStintMinutes,
            crews = crews?.Cars.OrderBy(c => c.Key).Select(c => new
            {
                index = c.Key,
                drivers = c.Value.Select(d => new { name = d.Name.Trim(), photo = d.Photo.Replace('\\', '/'), level = d.Level, nation = d.Nation }).ToList()
            }).ToList()
        }, JsonOptions);
    }

    private static object CarEntry(int index, Race race, Driver driver) => new
    {
        index,
        carId = driver.Car?.Trim() ?? string.Empty,
        driverName = driver.DriverName?.Trim() ?? string.Empty,
        team = driver.Team?.TeamName ?? string.Empty,
        @class = driver.Team is null ? string.Empty : RaceClassOrdering.ClassNameOf(race, driver.Team).Trim()
    };
}
