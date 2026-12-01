using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Online;

public static class LobbySettingsMapping
{
    /// <summary>
    /// The host edits the lobby's race with the Quick Race settings form; this is what of it goes out to the
    /// drivers, with the track and layout names they may not have installed.
    /// </summary>
    public static LobbyRaceSettings ToLobbySettings(
        this QuickRaceSettingsModel settings,
        IEnumerable<TrackOptionModel> tracks,
        IEnumerable<TrackLayoutOptionModel> layouts)
    {
        var track = string.IsNullOrWhiteSpace(settings.TrackName)
            ? null
            : tracks.FirstOrDefault(t => string.Equals(t.TrackId, settings.TrackName, StringComparison.OrdinalIgnoreCase));

        var layout = string.IsNullOrWhiteSpace(settings.TrackLayout)
            ? null
            : layouts.FirstOrDefault(l => string.Equals(l.LayoutId, settings.TrackLayout, StringComparison.OrdinalIgnoreCase));

        return new LobbyRaceSettings
        {
            TrackId = string.IsNullOrWhiteSpace(settings.TrackName) ? null : settings.TrackName,
            TrackName = track?.DisplayName ?? settings.TrackName,
            LayoutId = string.IsNullOrWhiteSpace(settings.TrackLayout) ? null : settings.TrackLayout,
            LayoutName = layout?.DisplayName ?? (string.IsNullOrWhiteSpace(settings.TrackLayout) ? null : settings.TrackLayout),
            NumberOfLaps = settings.NumberOfLaps,
            TimedRaceMinutes = settings.TimedRaceMinutes is > 0 ? settings.TimedRaceMinutes : null,
            QualifyingEnabled = settings.QualifyingEnabled,
            QualifyingMinutes = RaceFormRules.ClampQualifyingMinutes(settings.QualifyingMinutes),
            Weather = settings.Weather,
            SunAngle = settings.SunAngle,
            Penalties = settings.Penalties
        };
    }

    /// <summary>A car picked with the Quick Race driver picker, as an AI driver of the lobby.</summary>
    public static LobbyAiDriver ToLobbyAi(this QuickRaceEntryModel entry) =>
        new(entry.DriverName, new LobbyAiDetails(
            entry.Car,
            string.IsNullOrWhiteSpace(entry.Skin) ? null : entry.Skin,
            entry.CarDisplayName,
            entry.TeamName,
            entry.Nationality,
            entry.AiStrength,
            entry.AiStrengthMax,
            entry.AiAggression,
            entry.AiAggressionMax,
            entry.SourceDriverId));

    /// <summary>An AI driver of the lobby, as the Quick Race driver edit popup works on it.</summary>
    public static QuickRaceEntryModel ToEntry(this LobbyDriver driver) => new()
    {
        DriverName = driver.Name,
        Car = driver.Ai?.Car ?? string.Empty,
        Skin = driver.Ai?.Skin ?? string.Empty,
        CarDisplayName = driver.Ai?.CarName ?? driver.Ai?.Car ?? string.Empty,
        TeamName = driver.Ai?.TeamName,
        Nationality = driver.Ai?.Nationality,
        AiStrength = driver.Ai?.Strength,
        AiStrengthMax = driver.Ai?.StrengthMax,
        AiAggression = driver.Ai?.Aggression,
        AiAggressionMax = driver.Ai?.AggressionMax,
        SourceDriverId = driver.Ai?.SourceDriverId
    };

    public static string RaceLengthLabel(this LobbyRaceSettings settings) =>
        settings.TimedRaceMinutes is > 0
            ? RaceFormat.FormatDuration(settings.TimedRaceMinutes.Value * 60)
            : $"{settings.NumberOfLaps ?? 0} laps";

    public static string WeatherLabel(this LobbyRaceSettings settings) =>
        SessionConditionOptions.Weather.FirstOrDefault(w => w.Value == settings.Weather)?.Label ?? settings.Weather;
}
