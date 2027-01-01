namespace MulticlassRace.ViewModels;

/// <summary>One round of a real calendar. The circuit is only a name: the track may not be installed in the game.</summary>
/// <param name="Date">The day the race starts.</param>
/// <param name="PracticeDaysBefore">How many days before the race the cars first practise.</param>
/// <param name="QualifyingDaysBefore">How many days before the race the grid is decided.</param>
public sealed record PresetRound(
    string Name, string Circuit, string Country, DateOnly Date, int Minutes, int PracticeDaysBefore = 2, int QualifyingDaysBefore = 1)
{
    public DateOnly PracticeDate => Date.AddDays(-PracticeDaysBefore);

    public DateOnly QualifyingDate => Date.AddDays(-QualifyingDaysBefore);
}

public sealed record PresetClass(string Name, string Color);

/// <summary>A real championship season that a new championship can be created from.</summary>
public sealed record ChampionshipPreset(
    string Key,
    string Name,
    string FullName,
    string SeasonName,
    string Color,
    IReadOnlyList<PresetClass> Classes,
    IReadOnlyList<PresetRound> Rounds)
{
    public string ClassNames => string.Join(" › ", Classes.Select(c => c.Name));

    /// <summary>Name for a class setting with this preset's classes that no existing setting has: "IMSA", then "IMSA 2027", "IMSA 2027 (2)"...</summary>
    public string FreeClassSettingName(IEnumerable<string> existingNames)
    {
        var taken = existingNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var full = $"{Name} {SeasonName}";

        return new[] { Name, full }
            .Concat(Enumerable.Range(2, taken.Count + 1).Select(n => $"{full} ({n})"))
            .First(name => !taken.Contains(name));
    }
}

/// <summary>What the user chose in the preset dialog.</summary>
public class ChampionshipPresetFormModel
{
    public required string PresetKey { get; set; }

    public required string ChampionshipName { get; set; }

    public required string SeasonName { get; set; }

    /// <summary>An existing class setting, or null to create the preset's own classes.</summary>
    public Guid? ClassSettingId { get; set; }

    public Guid PointSettingId { get; set; }
}

public sealed record CreatedChampionship(Guid ChampionshipId, Guid SeasonId, int RaceCount);
