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
    bool SteamRunning = true,
    PlayerClassProblem? PlayerProblem = null,
    string? PlayerNotEnteredName = null,
    int WithoutCarCount = 0)
{
    /// <summary>
    /// The player could race but their team or driver is unticked. Not raised before any team is entered:
    /// the race still has to be set up then.
    /// </summary>
    public string? PlayerNotEnteredMessage => PlayerProblem is null && HasEnteredTeams && PlayerNotEnteredName is not null
        ? AppText.Get("sessions.playerNotEntered", PlayerNotEnteredName)
        : null;

    public string? WithoutCarMessage => WithoutCarCount > 0 ? AppText.Get("sessions.withoutCar", WithoutCarCount) : null;

    public bool HasSessionData => Sessions?.Any(s => s.DriverStandings.Any()) == true;

    public bool HasQualifyingData => HasDataFor(SessionType.Qualifying);

    public bool HasPracticeData => HasDataFor(SessionType.Practice);

    public bool HasSelectedSessionData => HasDataFor(SelectedSessionType);

    public bool CanOpenPractice => HasEnteredTeams && PracticeSessionMinutes != 0;

    public bool CanOpenQualifying => HasEnteredTeams;

    public bool CanOpenRace => HasEnteredTeams && HasQualifyingData;

    public bool HasRaceTrack => !string.IsNullOrWhiteSpace(TrackName);

    /// <summary>The session can start, but the user is asked first whether to leave some cars out.</summary>
    public bool ExceedsPitCapacity => HasRaceTrack && TrackPitCount is > 0 && EnteredCarCount > TrackPitCount.Value;

    public bool CanStartSession =>
        PlayerProblem is null && PlayerNotEnteredMessage is null && WithoutCarCount == 0 && SteamRunning && HasRaceTrack && !HasSelectedSessionData &&
        (SelectedSessionType != SessionType.Practice || CanOpenPractice) &&
        (SelectedSessionType != SessionType.Qualifying || CanOpenQualifying) &&
        (SelectedSessionType != SessionType.Race || CanOpenRace);

    /// <summary>Why a session cannot start, or that it cannot start with every car; null when all is well.</summary>
    public string? StartSessionTitle
    {
        get
        {
            if (PlayerProblem is not null)
            {
                return PlayerProblem.Message;
            }

            if (PlayerNotEnteredMessage is { } notEntered)
            {
                return notEntered;
            }

            if (WithoutCarMessage is { } withoutCar)
            {
                return withoutCar;
            }

            if (!SteamRunning)
            {
                return AppText.Get("quickRace.steamNotRunning");
            }

            if (!HasRaceTrack)
            {
                return AppText.Get("sessions.needTrack");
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

            if (HasSelectedSessionData)
            {
                return AppText.Get(SelectedSessionType switch
                {
                    SessionType.Practice => "sessions.hasDataPractice",
                    SessionType.Qualifying => "sessions.hasDataQualifying",
                    _ => "sessions.hasDataRace"
                });
            }

            // Not for the race: only the cars that qualified start it, which can be fewer than are entered.
            return ExceedsPitCapacity && SelectedSessionType != SessionType.Race
                ? AppText.Get("sessions.tooManyCars", EnteredCarCount, TrackPitCount ?? 0)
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
