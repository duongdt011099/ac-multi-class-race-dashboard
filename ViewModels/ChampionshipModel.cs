namespace MulticlassRace.ViewModels;

public class ChampionshipModel
{
    public Guid ChampionshipId { get; set; }

    public required string ChampionshipName { get; set; }

    public int SeasonCount { get; set; }

    /// <summary>Seasons with all of their rounds finished.</summary>
    public int CompletedSeasonCount { get; set; }

    /// <summary>Share of seasons completed, 0-100.</summary>
    public int CompletedPercent => SeasonCount > 0 ? CompletedSeasonCount * 100 / SeasonCount : 0;

    /// <summary>Rounds finished and planned over all seasons.</summary>
    public int FinishedRaceCount { get; set; }

    public int RoundCount { get; set; }

    public int FinishedRacePercent => RoundCount > 0 ? Math.Min(100, FinishedRaceCount * 100 / RoundCount) : 0;

    /// <summary>The first unfinished race of the season being raced; null when nothing is planned.</summary>
    public string? NextRaceName { get; set; }

    /// <summary>Track whose photo stands behind the championship: the next race's, else any race that has one.</summary>
    public string? CoverTrack { get; set; }

    public string? CoverLayout { get; set; }

    public bool IsActive { get; set; } = true;
}