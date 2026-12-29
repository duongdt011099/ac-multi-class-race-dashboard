using MulticlassRace.Models;

namespace MulticlassRace.Services.Races;

/// <summary>
/// Remembers the last session the dashboard handed off to Assetto Corsa so an
/// auto-detected result file knows which race it belongs to.
/// </summary>
public sealed record SessionLaunch(
    Guid RaceId,
    SessionType SessionType,
    string RaceName,
    string SeasonName,
    string ChampionshipName,
    string TrackName,
    DateTimeOffset LaunchedAt,
    bool IsQuickRace = false,
    string? TrackLayout = null,
    bool IsCareer = false);

public class SessionLaunchTracker
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    /// <summary>Steam may close the game and start it again right after a launch.</summary>
    private static readonly TimeSpan RestartWindow = TimeSpan.FromSeconds(60);

    /// <summary>A game that has not shown up by then did not start.</summary>
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);

    private readonly object _gate = new();
    private SessionLaunch? _current;
    private bool _isPlaying;
    private bool _wasSeen;

    public event Action? Changed;

    public SessionLaunch? Current
    {
        get
        {
            lock (_gate)
            {
                return _current is not null && DateTimeOffset.UtcNow - _current.LaunchedAt < Lifetime
                    ? _current
                    : null;
            }
        }
    }

    /// <summary>The session being played in the game right now; null when it is closed or was started some other way.</summary>
    public SessionLaunch? Playing
    {
        get
        {
            lock (_gate)
            {
                return _isPlaying ? _current : null;
            }
        }
    }

    /// <summary>Told every second whether the game's process exists.</summary>
    public void ObserveGame(bool isRunning)
    {
        lock (_gate)
        {
            if (_current is null)
            {
                return;
            }

            var age = DateTimeOffset.UtcNow - _current.LaunchedAt;
            var before = _isPlaying;

            if (isRunning)
            {
                _wasSeen = true;
                _isPlaying |= age < RestartWindow;
            }
            else if (_wasSeen || age > StartTimeout)
            {
                _isPlaying = false;
            }

            if (before == _isPlaying)
            {
                return;
            }
        }

        Changed?.Invoke();
    }

    public void Record(SessionLaunch launch)
    {
        lock (_gate)
        {
            _current = launch;
            _isPlaying = true;
            _wasSeen = false;
        }

        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _current = null;
            _isPlaying = false;
        }

        Changed?.Invoke();
    }
}
