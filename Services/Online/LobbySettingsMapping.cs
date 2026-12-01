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

    public static string RaceLengthLabel(this LobbyRaceSettings settings) =>
        settings.TimedRaceMinutes is > 0
            ? RaceFormat.FormatDuration(settings.TimedRaceMinutes.Value * 60)
            : $"{settings.NumberOfLaps ?? 0} laps";

    public static string WeatherLabel(this LobbyRaceSettings settings) =>
        SessionConditionOptions.Weather.FirstOrDefault(w => w.Value == settings.Weather)?.Label ?? settings.Weather;
}
