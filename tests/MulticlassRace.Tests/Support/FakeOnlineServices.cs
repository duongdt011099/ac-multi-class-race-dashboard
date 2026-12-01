using MulticlassRace.Builders;
using MulticlassRace.Services.Online;

namespace MulticlassRace.Tests.Support;

/// <summary>A race server that only records what it was asked to run.</summary>
public sealed class FakeOnlineRaceServer : IOnlineRaceServer
{
    public List<AcServerRace> Started { get; } = new();

    public int Stops { get; private set; }

    /// <summary>Set to make the next start fail with this message.</summary>
    public string? FailWith { get; set; }

    public bool IsRunning { get; private set; }

    public event Action<string?>? Exited;

    public event Action<string>? ResultWritten;

    public Task StartAsync(AcServerRace race, CancellationToken cancellationToken = default)
    {
        if (FailWith is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        Started.Add(race);
        IsRunning = true;
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        Stops++;
        IsRunning = false;
        return Task.CompletedTask;
    }

    /// <summary>The server writing a session's result file.</summary>
    public void WriteResult(string path) => ResultWritten?.Invoke(path);

    /// <summary>The server stopping by itself (race over, or a crash).</summary>
    public void Exit(string? problem)
    {
        IsRunning = false;
        Exited?.Invoke(problem);
    }
}

public sealed class FakeSteamIdentity(string? steamId = null) : ISteamIdentity
{
    public string? GetSteamId() => steamId;
}
