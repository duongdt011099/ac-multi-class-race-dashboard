using System.Text.Json;
using MulticlassRace.Infrastructure;

namespace MulticlassRace.Platforms.Linux;

/// <summary>The desktop settings, in a small file, and the autostart entry that follows from them. Everything is off at first.</summary>
internal sealed class LinuxDesktopSettings : IDesktopSettings
{
    private readonly Lock _gate = new();
    private readonly LinuxFolders _folders;
    private readonly string _path;
    private Values _values;

    public LinuxDesktopSettings(LinuxFolders folders)
    {
        _folders = folders;
        _path = Path.Combine(folders.Data, "desktop.json");
        _values = Load();
    }

    /// <summary>There is no window to close: closing the browser tab always leaves the app running.</summary>
    public bool CloseToTray
    {
        get => true;
        set { }
    }

    public bool StartWithWindows
    {
        get { lock (_gate) { return _values.StartAtSignIn; } }
        set
        {
            lock (_gate)
            {
                Save(_values with { StartAtSignIn = value });
                ApplyAutostart();
            }
        }
    }

    public bool AllowPreRelease
    {
        get { lock (_gate) { return _values.AllowPreRelease; } }
        set { lock (_gate) { Save(_values with { AllowPreRelease = value }); } }
    }

    /// <summary>Makes the entry match the setting. Run at every start, so it follows an AppImage that was moved or renamed.</summary>
    public void SyncAutostart()
    {
        lock (_gate)
        {
            ApplyAutostart();
        }
    }

    private void ApplyAutostart()
    {
        var path = DesktopEntry.AutostartPath(_folders);

        try
        {
            if (_values.StartAtSignIn)
            {
                DesktopEntry.Write(path, _folders, LinuxPlatformFactory.AutostartArgument);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The setting is still remembered; the next start tries again.
        }
    }

    private Values Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<Values>(File.ReadAllText(_path)) ?? new Values() : new Values();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Values();
        }
    }

    private void Save(Values values)
    {
        _values = values;

        try
        {
            File.WriteAllText(_path, JsonSerializer.Serialize(values));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Applied for this run only.
        }
    }

    private sealed record Values
    {
        public bool StartAtSignIn { get; init; }

        public bool AllowPreRelease { get; init; }
    }
}
