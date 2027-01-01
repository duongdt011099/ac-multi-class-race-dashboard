using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Championships;

/// <summary>
/// The real calendars offered when creating a championship, as published for 2027 (checked December 2026).
/// Sponsor names are left out. To move to a new season, replace the rounds and the season name.
/// Sources: fiawec.com, imsa.com / sportscar365.com, europeanlemansseries.com and the 2027 season pages on Wikipedia.
///
/// The 2027 timetables are not out yet, so the days of practice and qualifying follow those of 2026: practice two days
/// before the race and qualifying the day before, except at Le Mans (Wednesday and Thursday) and Daytona (qualifying on
/// Thursday). Where the real event has both on one day (Daytona, Long Beach, Detroit), practice is a day earlier here.
/// </summary>
public static class ChampionshipPresets
{
    private const string Usa = "United States";
    private const string Uk = "United Kingdom";

    public static IReadOnlyList<ChampionshipPreset> All { get; } =
    [
        new("wec", "WEC", "FIA World Endurance Championship", "2027", "#2f7de1",
            [new("Hypercar", "#e10600"), new("LMGT3", "#3fa34d")],
            [
                // Qatar is run over 1812 km with a ten-hour limit, so the limit is used as its length.
                Round("Qatar 1812 km", "Lusail International Circuit", "Qatar", 3, 27, 10 * 60),
                Round("6 Hours of Imola", "Imola", "Italy", 4, 11, 6 * 60),
                Round("6 Hours of Silverstone", "Silverstone", Uk, 4, 25, 6 * 60),
                Round("6 Hours of Spa-Francorchamps", "Spa-Francorchamps", "Belgium", 5, 15, 6 * 60),
                Round("24 Hours of Le Mans", "Circuit de la Sarthe", "France", 6, 12, 24 * 60, practiceDaysBefore: 3, qualifyingDaysBefore: 2),
                Round("6 Hours of São Paulo", "Interlagos", "Brazil", 7, 11, 6 * 60),
                Round("Lone Star Le Mans", "Circuit of the Americas", Usa, 9, 12, 6 * 60),
                Round("6 Hours of Fuji", "Fuji Speedway", "Japan", 9, 26, 6 * 60),
                Round("8 Hours of Bahrain", "Bahrain International Circuit", "Bahrain", 11, 6, 8 * 60)
            ]),
        new("imsa", "IMSA", "IMSA WeatherTech SportsCar Championship", "2027", "#e8a317",
            [new("GTP", "#e10600"), new("LMP2", "#0057b8"), new("GTD Pro", "#a83232"), new("GTD", "#3fa34d")],
            [
                Round("24 Hours of Daytona", "Daytona International Speedway", Usa, 1, 30, 24 * 60, practiceDaysBefore: 3, qualifyingDaysBefore: 2),
                Round("12 Hours of Sebring", "Sebring International Raceway", Usa, 3, 20, 12 * 60),
                Round("Grand Prix of Long Beach", "Long Beach Street Circuit", Usa, 4, 17, 100),
                Round("Monterey SportsCar Championship", "Laguna Seca", Usa, 5, 2, 160),
                Round("Detroit Sports Car Classic", "Detroit Street Circuit", Usa, 6, 5, 100),
                Round("6 Hours of The Glen", "Watkins Glen International", Usa, 6, 27, 6 * 60),
                Round("Chevrolet Grand Prix", "Canadian Tire Motorsport Park (Mosport)", "Canada", 7, 11, 160),
                Round("SportsCar Endurance Grand Prix", "Road America", Usa, 8, 8, 6 * 60),
                Round("GT Challenge at VIR", "Virginia International Raceway", Usa, 8, 22, 160),
                Round("Battle on the Bricks", "Indianapolis Motor Speedway", Usa, 9, 19, 160),
                Round("Petit Le Mans", "Road Atlanta", Usa, 10, 9, 10 * 60)
            ]),
        new("elms", "ELMS", "European Le Mans Series", "2027", "#23a6a0",
            [new("LMP2 Pro", "#0057b8"), new("LMP2", "#2f9be1"), new("LMP3", "#7b3fb5"), new("LMGT3", "#3fa34d")],
            [
                Round("4 Hours of Barcelona", "Barcelona-Catalunya", "Spain", 3, 14, 4 * 60),
                Round("4 Hours of Le Castellet", "Paul Ricard", "France", 5, 1, 4 * 60),
                Round("4 Hours of Imola", "Imola", "Italy", 7, 4, 4 * 60),
                Round("4 Hours of Spa-Francorchamps", "Spa-Francorchamps", "Belgium", 8, 22, 4 * 60),
                Round("4 Hours of Silverstone", "Silverstone", Uk, 9, 5, 4 * 60),
                Round("4 Hours of Portimão", "Algarve International Circuit", "Portugal", 10, 16, 4 * 60)
            ])
    ];

    public static ChampionshipPreset? Find(string key) => All.FirstOrDefault(p => p.Key == key);

    private static PresetRound Round(
        string name, string circuit, string country, int month, int day, int minutes, int practiceDaysBefore = 2, int qualifyingDaysBefore = 1)
        => new(name, circuit, country, new DateOnly(2027, month, day), minutes, practiceDaysBefore, qualifyingDaysBefore);
}
