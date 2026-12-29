namespace MulticlassRace.Models;

public class Team
{
    public Guid TeamId { get; set; }

    /// <summary>The championship this belongs to; null for the ones in the main menu, which championships only copy.</summary>
    public Guid? ChampionshipId { get; set; }

    public required string TeamName { get; set; }

    public string? TeamLogo { get; set; }

    public ICollection<ClassSettingItem> ClassSettingItems { get; set; } = new List<ClassSettingItem>();

    public ICollection<Driver> Drivers { get; set; } = new List<Driver>();

    public bool IsActive { get; set; } = true;
}