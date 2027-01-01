using MulticlassRace.Models;

namespace MulticlassRace.ViewModels;

public enum TrophyTier
{
    Gold,
    Silver,
    Bronze,
    Diamond
}

public class AchievementModel
{
    public Guid AchievementId { get; set; }

    public AchievementType Type { get; set; }

    /// <summary>Won in career mode; <see cref="ChampionshipName"/> is the team then.</summary>
    public bool IsCareer { get; set; }

    public string DriverName { get; set; } = string.Empty;

    public string ChampionshipName { get; set; } = string.Empty;

    public string SeasonName { get; set; } = string.Empty;

    public string? RaceName { get; set; }

    public string? TrackName { get; set; }

    public string? ClassName { get; set; }

    public int Points { get; set; }

    public int Position { get; set; }

    public DateTime EarnedAt { get; set; }

    public bool IsSeasonTrophy => Type is AchievementType.SeasonChampion
        or AchievementType.SeasonRunnerUp or AchievementType.SeasonThird;

    public bool IsChampion => Type == AchievementType.SeasonChampion;

    public TrophyTier Tier => Type switch
    {
        AchievementType.SeasonChampion => TrophyTier.Diamond,
        AchievementType.SeasonRunnerUp or AchievementType.RaceSecond => TrophyTier.Silver,
        AchievementType.SeasonThird or AchievementType.RaceThird => TrophyTier.Bronze,
        _ => TrophyTier.Gold
    };

    /// <summary>The word engraved on the cup.</summary>
    public string Badge => Type switch
    {
        AchievementType.SeasonChampion => AppText.Get("trophy.badge.champion"),
        AchievementType.SeasonRunnerUp => AppText.Get("trophy.badge.runnerUp"),
        AchievementType.SeasonThird => AppText.Get("trophy.badge.third"),
        AchievementType.RaceSecond => AppText.Get("trophy.badge.raceSecond"),
        AchievementType.RaceThird => AppText.Get("trophy.badge.raceThird"),
        _ => AppText.Get("trophy.badge.raceWinner")
    };

    /// <summary>The main text engraved on the cup: the race for a win, the season for a season trophy.</summary>
    public string Engraving => !IsSeasonTrophy
        ? (string.IsNullOrWhiteSpace(RaceName) ? SeasonName : RaceName)
        : SeasonName;

    public string TierImageUrl => $"images/trophies/{Tier.ToString().ToLowerInvariant()}.svg";

    public string Description => Type switch
    {
        AchievementType.SeasonChampion => AppText.Get("trophy.desc.champion", SeasonName),
        AchievementType.SeasonRunnerUp => AppText.Get("trophy.desc.runnerUp", SeasonName),
        AchievementType.SeasonThird => AppText.Get("trophy.desc.third", SeasonName),
        AchievementType.RaceSecond => AppText.Get("trophy.desc.raceSecond", Engraving, SeasonName),
        AchievementType.RaceThird => AppText.Get("trophy.desc.raceThird", Engraving, SeasonName),
        _ => AppText.Get("trophy.desc.raceWinner", Engraving, SeasonName)
    };
}
