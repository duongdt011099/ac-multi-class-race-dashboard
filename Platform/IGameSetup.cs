namespace MulticlassRace.Platform;

public enum GameSetupState
{
    Ok,
    Warning,
    Missing
}

/// <param name="Name">What was checked.</param>
/// <param name="Detail">Where it was found, or what to do about it.</param>
public sealed record GameSetupCheck(string Name, GameSetupState State, string Detail);

/// <summary>
/// The setup the app does itself on a platform without an installer, shown on the Game Config page. Not
/// registered where an installer has already done it.
/// </summary>
public interface IGameSetup
{
    Task<IReadOnlyList<GameSetupCheck>> CheckAsync();

    /// <summary>Copies the in-game Lua app into the game folder. Throws with a message for the user when it cannot.</summary>
    Task InstallLuaAppAsync();

    bool HasMenuEntry { get; }

    /// <summary>Adds the dashboard to the desktop's application menu.</summary>
    void AddMenuEntry();

    void RemoveMenuEntry();
}
