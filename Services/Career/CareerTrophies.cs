using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>
/// The cups a career earns, kept in the same cabinet as those of the championships: one for a podium in a race the player
/// drove (not a simulated one), and one for a top three in the championship of a series.
/// </summary>
public static class CareerTrophies
{
    /// <summary>What a career looked like before a change, so only what the change added earns something.</summary>
    public sealed record Before(IReadOnlySet<Guid> Finished, int Seasons);

    public static Before Remember(CareerState state) => new(
        state.Events.Where(e => e.Status == CareerEventStatus.Finished).Select(e => e.Id).ToHashSet(),
        state.History.Count);

    /// <summary>The championships the change brought to an end.</summary>
    public static IEnumerable<CareerSeasonRecord> NewRecords(CareerState state, Before before) => state.History.Skip(before.Seasons);

    public static List<Achievement> Earned(CareerState state, Before before)
    {
        var races = state.Events
            .Where(e => e.Status == CareerEventStatus.Finished && !before.Finished.Contains(e.Id))
            .Select(e => RaceTrophy(state, e));

        return races.Concat(NewRecords(state, before).Select(r => SeasonTrophy(state, r))).OfType<Achievement>().ToList();
    }

    /// <summary>The final table of a championship that just ended, for the same announcement as in championship mode.</summary>
    public static SeasonCompletion Completion(CareerState state, CareerSeasonRecord record)
    {
        var className = CareerCatalog.ClassName(record.Class, record.Series);

        return new SeasonCompletion(
            state.Id,
            SeasonName(record.Series, record.Year),
            state.TeamName,
            state.DriverName,
            className,
            record.Position,
            record.Points,
            CareerEngine.DriverStandings(state, record.Series, record.Class)
                // One line per car: the player first, or the driver who stands for it.
                .DistinctBy(s => s.Position)
                .Select(s => new SeasonStandingRow(s.Position, s.Name, s.Team, className, s.Points, s.IsPlayer))
                .ToList(),
            CareerCatalog.ClassColor(record.Class));
    }

    private static Achievement? RaceTrophy(CareerState state, CareerEvent ev)
    {
        if (ev.Report is { Simulated: true } || ev.Results.FirstOrDefault(r => r.IsPlayer) is not { ClassPosition: >= 1 and <= 3 } player)
        {
            return null;
        }

        var trophy = Create(state, ev.Series, ev.Date, player.Class, player.ClassPosition, player.Points);
        trophy.Type = player.ClassPosition switch
        {
            1 => AchievementType.RaceWin,
            2 => AchievementType.RaceSecond,
            _ => AchievementType.RaceThird
        };
        trophy.RaceName = ev.Name;
        trophy.TrackName = ev.Circuit;

        return trophy;
    }

    private static Achievement? SeasonTrophy(CareerState state, CareerSeasonRecord record)
    {
        if (record.Position is < 1 or > 3)
        {
            return null;
        }

        var ended = state.Events.Where(e => e.Series == record.Series).Max(e => e.Date);
        var trophy = Create(state, record.Series, ended, record.Class, record.Position, record.Points);
        trophy.Type = record.Position switch
        {
            1 => AchievementType.SeasonChampion,
            2 => AchievementType.SeasonRunnerUp,
            _ => AchievementType.SeasonThird
        };

        return trophy;
    }

    /// <summary>Dated in the career's own time, so the cup carries the year of the season it was won in.</summary>
    private static Achievement Create(CareerState state, string series, DateOnly date, CareerClass cls, int position, int points) => new()
    {
        AchievementId = Guid.NewGuid(),
        CareerId = state.Id,
        DriverName = state.DriverName,
        ChampionshipName = state.TeamName,
        SeasonName = SeasonName(series, date.Year),
        ClassName = CareerCatalog.ClassName(cls, series),
        Points = points,
        Position = position,
        EarnedAt = date.ToDateTime(TimeOnly.MinValue)
    };

    private static string SeasonName(string series, int year) => $"{CareerCatalog.FindSeries(series).Name} {year}";
}
