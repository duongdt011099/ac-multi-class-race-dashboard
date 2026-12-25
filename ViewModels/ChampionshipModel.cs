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

    public bool IsActive { get; set; } = true;
}