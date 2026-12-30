namespace MulticlassRace.Infrastructure;

/// <summary>
/// How the dashboard behaves as a desktop app: what the window's close button does, whether it starts
/// when you sign in, and which releases it updates to.
/// </summary>
public interface IDesktopSettings
{
    /// <summary>True: closing the window keeps the app running in the tray. False: closing it exits the app.</summary>
    bool CloseToTray { get; set; }

    /// <summary>Whether the app starts when the user signs in to the computer.</summary>
    bool StartWithWindows { get; set; }

    /// <summary>Whether updates include pre-releases (tags like v1.0.0-rc1). Off: only full releases.</summary>
    bool AllowPreRelease { get; set; }
}
