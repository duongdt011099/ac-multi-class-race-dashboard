using MulticlassRace.Models;

namespace MulticlassRace.ViewModels;

/// <summary>A driver of the player's team in one season: name, country and car.</summary>
public class SeasonDriverForm
{
    /// <summary>Null for a driver who is not saved in this season yet.</summary>
    public Guid? DriverId { get; set; }

    public string DriverName { get; set; } = string.Empty;

    public string? Nationality { get; set; }

    public string Car { get; set; } = string.Empty;

    public string CarDisplayName { get; set; } = string.Empty;

    /// <summary>Empty for a random skin.</summary>
    public string Skin { get; set; } = string.Empty;

    /// <summary>AI strength; only used for the second driver. Null uses the race's own strength.</summary>
    public AiRange? Strength { get; set; }
}

/// <summary>Who the player is in one season, with their team and an optional second driver.</summary>
public class SeasonPlayerForm : SeasonDriverForm
{
    /// <summary>Typed by the player. The championship's team of that name, or else a new or renamed one.</summary>
    public string TeamName { get; set; } = string.Empty;

    /// <summary>The team's class in the season; null when the season has no class setting of its own.</summary>
    public Guid? ClassItemId { get; set; }

    /// <summary>The AI teammate; null when the player races alone.</summary>
    public SeasonDriverForm? SecondDriver { get; set; }
}
