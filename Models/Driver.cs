using System.ComponentModel.DataAnnotations.Schema;

namespace MulticlassRace.Models;

public class Driver
{
    public Guid DriverId { get; set; }

    /// <summary>The championship this belongs to; null for the ones in the main menu, which championships only copy.</summary>
    public Guid? ChampionshipId { get; set; }

    public required string DriverName { get; set; }

    public required string CarDisplayName { get; set; }

    public required string Car { get; set; }

    public required string Skin { get; set; }

    public string? Nationality { get; set; }

    public int? Age { get; set; }

    /// <summary>AI aggression, or the low end of its range.</summary>
    public int? DriverAgression { get; set; }

    /// <summary>High end of the aggression range; null when the aggression is a single value.</summary>
    public int? DriverAgressionMax { get; set; }

    /// <summary>AI strength (AI_LEVEL), or the low end of its range.</summary>
    public int? DriverStrength { get; set; }

    /// <summary>High end of the strength range; null when the strength is a single value.</summary>
    public int? DriverStrengthMax { get; set; }

    [NotMapped]
    public AiRange? StrengthRange => AiRange.From(DriverStrength, DriverStrengthMax);

    [NotMapped]
    public AiRange? AggressionRange => AiRange.From(DriverAgression, DriverAgressionMax);

    public Team? Team { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The player of one or more seasons. Never part of the driver list; see <see cref="Season.PlayerDriverId"/>.</summary>
    public bool IsHuman { get; set; } = false;

    /// <summary>The player whose second driver this is: an AI car that races only in that player's seasons.</summary>
    public Guid? TeammateOfId { get; set; }
}