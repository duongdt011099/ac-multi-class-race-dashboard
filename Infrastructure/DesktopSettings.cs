using Microsoft.Win32;

namespace MulticlassRace.Infrastructure;

/// <summary>
/// How the dashboard behaves as a desktop app: what the window's close button does, whether it starts
/// when you sign in to Windows, and which releases it updates to.
/// </summary>
public interface IDesktopSettings
{
    /// <summary>True: closing the window keeps the app running in the tray. False: closing it exits the app.</summary>
    bool CloseToTray { get; set; }

    /// <summary>Whether the app starts, and opens its window, when the user signs in to Windows.</summary>
    bool StartWithWindows { get; set; }

    /// <summary>Whether updates include pre-releases (tags like v1.0.0-rc1). Off: only full releases.</summary>
    bool AllowPreRelease { get; set; }
}

/// <summary>
/// Kept in the registry under the same key the installer remembers the game folder in, rather than in
/// the database: the window reads <see cref="CloseToTray"/> on its own thread, and the sign-in entry has
/// to be right before anything else of the app has started. Those two default to on, which is how the app
/// behaved before they could be changed; pre-release updates are opt-in.
///
/// Starting at sign-in is a value under HKCU\...\Run pointing at this executable. Older versions used a
/// shortcut in the Startup folder instead; the installer removes it.
/// </summary>
public sealed class DesktopSettings : IDesktopSettings
{
    public const string SettingsKeyPath = @"Software\Endurance Race Dashboard";
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>The value name under the Run key. The installer deletes it on uninstall, so keep the two in sync.</summary>
    public const string RunValueName = "Endurance Race Dashboard";

    private const string CloseToTrayValue = "CloseToTray";
    private const string StartWithWindowsValue = "StartWithWindows";
    private const string AllowPreReleaseValue = "AllowPreRelease";

    private readonly Lock _gate = new();
    private readonly string _executablePath;
    private bool _closeToTray;
    private bool _startWithWindows;
    private bool _allowPreRelease;

    public DesktopSettings()
        : this(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "multi-class-race-dashboard.exe"))
    {
    }

    internal DesktopSettings(string executablePath)
    {
        _executablePath = executablePath;
        _closeToTray = ReadFlag(CloseToTrayValue, defaultValue: true);
        _startWithWindows = ReadFlag(StartWithWindowsValue, defaultValue: true);
        _allowPreRelease = ReadFlag(AllowPreReleaseValue, defaultValue: false);
    }

    public bool CloseToTray
    {
        get { lock (_gate) { return _closeToTray; } }
        set
        {
            lock (_gate)
            {
                _closeToTray = value;
                WriteFlag(CloseToTrayValue, value);
            }
        }
    }

    public bool StartWithWindows
    {
        get { lock (_gate) { return _startWithWindows; } }
        set
        {
            lock (_gate)
            {
                _startWithWindows = value;
                WriteFlag(StartWithWindowsValue, value);
                ApplyStartWithWindows(value);
            }
        }
    }

    public bool AllowPreRelease
    {
        get { lock (_gate) { return _allowPreRelease; } }
        set
        {
            lock (_gate)
            {
                _allowPreRelease = value;
                WriteFlag(AllowPreReleaseValue, value);
            }
        }
    }

    /// <summary>
    /// Makes the sign-in entry match the setting. Run at every start: the installer no longer creates the
    /// entry, and a moved install folder would otherwise leave it pointing at the old executable.
    /// </summary>
    public void SyncStartWithWindows()
    {
        lock (_gate)
        {
            ApplyStartWithWindows(_startWithWindows);
        }
    }

    private void ApplyStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

            if (enabled)
            {
                // No --open-dashboard: its absence is how Program recognises a start at sign-in. The window opens either way.
                var command = $"\"{_executablePath}\"";

                if (!string.Equals(key.GetValue(RunValueName) as string, command, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue(RunValueName, command, RegistryValueKind.String);
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // The setting is still remembered; the next start tries again.
        }
    }

    private static bool ReadFlag(string name, bool defaultValue)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKeyPath);
            return key?.GetValue(name) is int value ? value != 0 : defaultValue;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return defaultValue;
        }
    }

    private static void WriteFlag(string name, bool value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(SettingsKeyPath, writable: true);
            key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Applied for this run only.
        }
    }
}
