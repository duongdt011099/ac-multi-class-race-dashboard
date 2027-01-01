using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Mapping;

public static class ChampionshipMappings
{
    public static ChampionshipModel ToModel(this Championship championship)
    {
        // The season being raced: one already started, else the newest by name.
        var openRaces = championship.Seasons
            .Where(s => !s.IsFinished)
            .OrderByDescending(s => s.Races.Any(r => r.Status != RaceStatus.NotStarted))
            .ThenByDescending(s => s.SeasonName, StringComparer.OrdinalIgnoreCase)
            .SelectMany(s => s.Races
                .Where(r => r.Status != RaceStatus.Finished)
                .OrderBy(r => r.RoundNumber ?? int.MaxValue)
                .ThenBy(r => r.RaceName, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var cover = openRaces.Concat(championship.Seasons.SelectMany(s => s.Races))
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.TrackName));

        return new ChampionshipModel
        {
            ChampionshipId = championship.ChampionshipId,
            ChampionshipName = championship.ChampionshipName,
            SeasonCount = championship.Seasons.Count,
            CompletedSeasonCount = championship.Seasons.Count(s => s.IsFinished),
            FinishedRaceCount = championship.Seasons.Sum(s => s.Races.Count(r => r.Status == RaceStatus.Finished)),
            RoundCount = championship.Seasons.Sum(s => s.NumberOfRounds ?? s.Races.Count),
            NextRaceName = openRaces.FirstOrDefault()?.RaceName,
            CoverTrack = cover?.TrackName,
            CoverLayout = cover?.TrackLayout,
            IsActive = championship.IsActive
        };
    }

    public static ChampionshipFormModel ToFormModel(this Championship championship)
    {
        return new ChampionshipFormModel
        {
            ChampionshipId = championship.ChampionshipId,
            ChampionshipName = championship.ChampionshipName,
            IsActive = championship.IsActive
        };
    }

    public static SeasonModel ToModel(this Season season)
    {
        return new SeasonModel
        {
            SeasonId = season.SeasonId,
            SeasonName = season.SeasonName,
            RaceCount = season.Races.Count,
            NumberOfRounds = season.NumberOfRounds,
            FinishedRaceCount = season.Races.Count(r => r.Status == RaceStatus.Finished),
            IsFinished = season.IsFinished,
            FinishedAt = season.FinishedAt,
            ClassSettingId = season.ClassSettingId,
            ClassSettingName = season.ClassSetting?.ClassSettingName,
            PlayerName = season.PlayerDriver?.DriverName,
            PlayerCar = season.PlayerDriver?.CarDisplayName
        };
    }
}

public static class AchievementMappings
{
    public static AchievementModel ToModel(this Achievement achievement)
    {
        return new AchievementModel
        {
            AchievementId = achievement.AchievementId,
            Type = achievement.Type,
            IsCareer = achievement.CareerId is not null,
            DriverName = achievement.DriverName,
            ChampionshipName = achievement.ChampionshipName,
            SeasonName = achievement.SeasonName,
            RaceName = achievement.RaceName,
            TrackName = achievement.TrackName,
            ClassName = achievement.ClassName,
            Points = achievement.Points,
            Position = achievement.Position,
            EarnedAt = achievement.EarnedAt
        };
    }
}
