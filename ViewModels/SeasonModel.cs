namespace MulticlassRace.ViewModels;

/// <summary>Where a season stands, as shown in the championship's season list.</summary>
public enum SeasonState
{
    /// <summary>At least one race is finished, but not all rounds.</summary>
    InProgress,

    /// <summary>Rounds are set and no race is finished yet.</summary>
    NotStarted,

    /// <summary>The season predates rounds and has to be configured before it can be raced or finish.</summary>
    RoundsNotSet,

    /// <summary>All rounds are finished: the season is read-only and cannot be deleted.</summary>
    Completed
}

public class SeasonModel
{
    public Guid SeasonId { get; set; }

    public required string SeasonName { get; set; }

    public int RaceCount { get; set; }

    /// <summary>Null when the season predates rounds and has not been configured yet.</summary>
    public int? NumberOfRounds { get; set; }

    public bool HasRounds => NumberOfRounds is not null;

    /// <summary>Races of the season that already have a result.</summary>
    public int FinishedRaceCount { get; set; }

    public bool IsFinished { get; set; }

    public DateTime? FinishedAt { get; set; }

    /// <summary>No more races can be added once the season holds all of its rounds.</summary>
    public bool IsFull => NumberOfRounds is { } rounds && RaceCount >= rounds;

    public Guid? ClassSettingId { get; set; }

    public string? ClassSettingName { get; set; }

    /// <summary>The player's driver name in this season; null until they chose a driver and car.</summary>
    public string? PlayerName { get; set; }

    public string? PlayerCar { get; set; }

    public SeasonState State => IsFinished ? SeasonState.Completed
        : !HasRounds ? SeasonState.RoundsNotSet
        : FinishedRaceCount > 0 ? SeasonState.InProgress
        : SeasonState.NotStarted;

    /// <summary>Completed seasons are read-only, so only unfinished ones can be deleted.</summary>
    public bool CanDelete => !IsFinished;

    public string StateLabel => State switch
    {
        SeasonState.Completed => AppText.Get("season.state.completed"),
        SeasonState.InProgress => AppText.Get("season.state.inProgress"),
        SeasonState.NotStarted => AppText.Get("season.state.notStarted"),
        _ => AppText.Get("season.state.roundsNotSet")
    };

    public string StateDescription => State switch
    {
        SeasonState.Completed => AppText.Get("season.stateDesc.completed"),
        SeasonState.RoundsNotSet => AppText.Get("season.stateDesc.roundsNotSet"),
        SeasonState.InProgress => AppText.Get("season.stateDesc.inProgress"),
        _ => AppText.Get("season.stateDesc.notStarted")
    };

    /// <summary>Share of rounds finished, 0-100; 0 when rounds are not set.</summary>
    public int ProgressPercent => IsFinished ? 100
        : NumberOfRounds is > 0 and var rounds ? Math.Clamp(FinishedRaceCount * 100 / rounds, 0, 100)
        : 0;

    /// <summary>"5 / 8" rounds finished, or "—" while rounds are not set.</summary>
    public string ProgressText => NumberOfRounds is { } rounds ? $"{FinishedRaceCount} / {rounds}" : "—";

    /// <summary>Completed seasons are read-only, so they cannot be edited.</summary>
    public bool CanEdit => !IsFinished;
}
