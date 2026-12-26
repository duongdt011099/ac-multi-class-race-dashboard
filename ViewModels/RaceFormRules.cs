namespace MulticlassRace.ViewModels;

/// <summary>Layout, estimate and validation rules behind the race form.</summary>
public static class RaceFormRules
{
    public const int MaxPracticeMinutes = 90;

    public const int MinQualifyingMinutes = 5;

    public const int MaxQualifyingMinutes = 90;

    public const int MinTimedRaceMinutes = 5;

    public const int MaxTimedRaceMinutes = 24 * 60;

    /// <summary>Null (or zero) means a lap-limited race; otherwise the length is kept within 5 minutes – 24 hours.</summary>
    public static int? NormalizeTimedRaceMinutes(int? minutes)
        => minutes is > 0 ? Math.Clamp(minutes.Value, MinTimedRaceMinutes, MaxTimedRaceMinutes) : null;

    /// <summary>A blank layout id is the track's default configuration.</summary>
    public static bool HasDefaultLayout(IReadOnlyCollection<TrackLayoutOptionModel> layouts)
        => layouts.Any(layout => string.IsNullOrWhiteSpace(layout.LayoutId));

    /// <summary>A layout must be picked only when the track has layouts but no default one.</summary>
    public static bool RequiresLayout(IReadOnlyCollection<TrackLayoutOptionModel> layouts)
        => layouts.Count > 0 && !HasDefaultLayout(layouts);

    public static bool ShowTrackPreview(RaceFormModel form, IReadOnlyCollection<TrackLayoutOptionModel> layouts)
    {
        return !string.IsNullOrWhiteSpace(form.TrackName) &&
               (!string.IsNullOrWhiteSpace(form.TrackLayout) || layouts.Count == 0 || HasDefaultLayout(layouts));
    }

    public static int ClampPracticeMinutes(int? minutes) => Math.Clamp(minutes ?? 20, 0, MaxPracticeMinutes);

    public static int ClampQualifyingMinutes(int? minutes)
        => Math.Clamp(minutes ?? 20, MinQualifyingMinutes, MaxQualifyingMinutes);

    /// <summary>Estimated race length in seconds, or null when laps or a best lap time are unknown.</summary>
    public static int? EstimateDurationSeconds(int? laps, int? bestLapTimeMs)
    {
        return laps is > 0 && bestLapTimeMs is > 0
            ? (int)Math.Round((double)laps.Value * bestLapTimeMs.Value / 1000.0)
            : null;
    }

    /// <summary>The first reason the race cannot be saved, or null when it can.</summary>
    public static string? Validate(RaceFormModel form, IReadOnlyCollection<TrackLayoutOptionModel> layouts)
    {
        if (string.IsNullOrWhiteSpace(form.RaceName))
        {
            return AppText.Get("raceEdit.nameRequired");
        }

        if (string.IsNullOrWhiteSpace(form.TrackName) && !form.TrackOptional)
        {
            return AppText.Get("raceEdit.trackRequired");
        }

        if (RequiresLayout(layouts) && string.IsNullOrWhiteSpace(form.TrackLayout))
        {
            return AppText.Get("raceEdit.layoutRequired");
        }

        if (form.TimedRaceMinutes is { } timed && (timed < MinTimedRaceMinutes || timed > MaxTimedRaceMinutes))
        {
            return AppText.Get("raceEdit.timedRange", MinTimedRaceMinutes);
        }

        if (form.PointSettingId == Guid.Empty)
        {
            return AppText.Get("raceEdit.pointSettingRequired");
        }

        if (form.ClassSettingId == Guid.Empty)
        {
            return AppText.Get("raceEdit.classSettingRequired");
        }

        return null;
    }
}
