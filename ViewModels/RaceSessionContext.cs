using MulticlassRace.Models;

namespace MulticlassRace.ViewModels;

public enum RacePopupTab
{
    Teams,
    Practice,
    Qualifying,
    Race
}

/// <summary>
/// What is known about a race when deciding which session tabs can open and whether a session can
/// start. Pure so the rules can be tested without rendering the dialog.
/// </summary>
public sealed record RaceSessionContext(
    bool HasEnteredTeams,
    IReadOnlyCollection<SessionModel>? Sessions,
    int? PracticeSessionMinutes,
    string? TrackName,
    int? TrackPitCount,
    int EnteredCarCount,
    SessionType SelectedSessionType,
    bool SteamRunning = true)
{
    public bool HasSessionData => Sessions?.Any(s => s.DriverStandings.Any()) == true;

    public bool HasQualifyingData => HasDataFor(SessionType.Qualifying);

    public bool HasPracticeData => HasDataFor(SessionType.Practice);

    public bool HasSelectedSessionData => HasDataFor(SelectedSessionType);

    public bool CanOpenPractice => HasEnteredTeams && PracticeSessionMinutes != 0;

    public bool CanOpenQualifying => HasEnteredTeams;

    public bool CanOpenRace => HasEnteredTeams && HasQualifyingData;

    public bool HasRaceTrack => !string.IsNullOrWhiteSpace(TrackName);

    public bool ExceedsPitCapacity => HasRaceTrack && TrackPitCount is > 0 && EnteredCarCount > TrackPitCount.Value;

    public bool CanStartSession =>
        SteamRunning && HasRaceTrack && !ExceedsPitCapacity && !HasSelectedSessionData &&
        (SelectedSessionType != SessionType.Practice || CanOpenPractice) &&
        (SelectedSessionType != SessionType.Qualifying || CanOpenQualifying) &&
        (SelectedSessionType != SessionType.Race || CanOpenRace);

    /// <summary>Why a session cannot start, or null when it can.</summary>
    public string? StartSessionTitle
    {
        get
        {
            if (!SteamRunning)
            {
                return AppText.Get("quickRace.steamNotRunning");
            }

            if (!HasRaceTrack)
            {
                return AppText.Get("sessions.needTrack");
            }

            if (ExceedsPitCapacity)
            {
                return AppText.Get("sessions.tooManyCars", EnteredCarCount, TrackPitCount ?? 0);
            }

            if (SelectedSessionType == SessionType.Practice && !CanOpenPractice)
            {
                return AppText.Get("sessions.practiceDisabled");
            }

            if (SelectedSessionType == SessionType.Qualifying && !CanOpenQualifying)
            {
                return AppText.Get("sessions.needTeam");
            }

            if (SelectedSessionType == SessionType.Race && !CanOpenRace)
            {
                return AppText.Get("sessions.needQualifying");
            }

            return HasSelectedSessionData
                ? AppText.Get(SelectedSessionType switch
                {
                    SessionType.Practice => "sessions.hasDataPractice",
                    SessionType.Qualifying => "sessions.hasDataQualifying",
                    _ => "sessions.hasDataRace"
                })
                : null;
        }
    }

    /// <summary>The tab (and session type) to show when the dialog first opens.</summary>
    public (RacePopupTab Tab, SessionType Session) InitialTab()
    {
        if (!HasEnteredTeams)
        {
            return (RacePopupTab.Teams, SessionType.Race);
        }

        if (HasQualifyingData)
        {
            return (RacePopupTab.Race, SessionType.Race);
        }

        if (CanOpenPractice && !HasPracticeData)
        {
            return (RacePopupTab.Practice, SessionType.Practice);
        }

        return (RacePopupTab.Qualifying, SessionType.Qualifying);
    }

    private bool HasDataFor(SessionType type)
        => Sessions?.Any(s => s.SessionType == type && s.DriverStandings.Any()) == true;
}
