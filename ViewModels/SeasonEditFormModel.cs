namespace MulticlassRace.ViewModels;

/// <summary>The Edit season dialog: number of rounds, and the class system for older seasons that have none.</summary>
public class SeasonEditFormModel
{
    public Guid SeasonId { get; init; }

    public required string SeasonName { get; init; }

    public int? NumberOfRounds { get; set; }

    /// <summary>Rounds cannot go below the races the season already holds.</summary>
    public int MinRounds { get; init; }

    public int MaxRounds => Models.Season.MaxRounds;

    /// <summary>Races already in the season; rounds cannot be set below it.</summary>
    public int RaceCount { get; init; }

    public string RoundsHint => RaceCount > 0
        ? $"At least {MinRounds}, since {RaceCount} race{(RaceCount == 1 ? " is" : "s are")} already added. The season finishes when this many races are finished."
        : "The season finishes when this many races are finished.";

    /// <summary>Fixed once set; only older seasons without one can pick it (once).</summary>
    public bool ClassSettingLocked { get; init; }

    public string? ClassSettingName { get; init; }

    public Guid ClassSettingId { get; set; }

    public bool CanDelete { get; init; }

    public int? OriginalRounds { get; init; }

    public bool RoundsChanged => NumberOfRounds is not null && NumberOfRounds != OriginalRounds;

    public bool ClassSettingChosen => !ClassSettingLocked && ClassSettingId != Guid.Empty;

    public static SeasonEditFormModel From(SeasonModel season) => new()
    {
        SeasonId = season.SeasonId,
        SeasonName = season.SeasonName,
        NumberOfRounds = season.NumberOfRounds,
        OriginalRounds = season.NumberOfRounds,
        MinRounds = Math.Max(Models.Season.MinRounds, season.RaceCount),
        RaceCount = season.RaceCount,
        ClassSettingLocked = season.ClassSettingId is not null,
        ClassSettingName = season.ClassSettingName,
        ClassSettingId = season.ClassSettingId ?? Guid.Empty,
        CanDelete = season.CanDelete
    };
}
