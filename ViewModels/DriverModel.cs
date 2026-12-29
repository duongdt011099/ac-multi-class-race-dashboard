using MulticlassRace.Models;

namespace MulticlassRace.ViewModels;

public class DriverModel
{
    public Guid DriverId { get; set; }

    public required string DriverName { get; set; }

    public required string CarDisplayName { get; set; }

    public required string Car { get; set; }

    public required string Skin { get; set; }

    public bool HasCar => !string.IsNullOrWhiteSpace(Car);

    public string? LiveryImageUrl { get; set; }

    public string? CarImageUrl { get; set; }

    public string? Nationality { get; set; }

    public int? Age { get; set; }

    public int? DriverAgression { get; set; }

    public int? DriverAgressionMax { get; set; }

    public int? DriverStrength { get; set; }

    public int? DriverStrengthMax { get; set; }

    /// <summary>AI strength as a range; null when not set. Setting it fills both columns.</summary>
    public AiRange? StrengthRange
    {
        get => AiRange.From(DriverStrength, DriverStrengthMax);
        set => (DriverStrength, DriverStrengthMax) = (value?.Min, value?.StoredMax);
    }

    /// <summary>AI aggression as a range; null when not set. Setting it fills both columns.</summary>
    public AiRange? AggressionRange
    {
        get => AiRange.From(DriverAgression, DriverAgressionMax);
        set => (DriverAgression, DriverAgressionMax) = (value?.Min, value?.StoredMax);
    }

    public string? TeamName { get; set; }

    public Guid? TeamId { get; set; }

    public string? TeamLogo { get; set; }

    public List<ClassTagModel> ClassTags { get; set; } = new();

    public bool IsActive { get; set; } = true;

    public bool IsHuman { get; set; }

    /// <summary>The player's second driver in the season, if they have one.</summary>
    public string? SecondDriverName { get; set; }
}
