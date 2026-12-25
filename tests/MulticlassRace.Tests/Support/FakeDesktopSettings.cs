using MulticlassRace.Infrastructure;

namespace MulticlassRace.Tests.Support;

/// <summary>The real one reads and writes the registry of the user running the tests.</summary>
public sealed class FakeDesktopSettings : IDesktopSettings
{
    public bool CloseToTray { get; set; } = true;

    public bool StartWithWindows { get; set; } = true;

    public bool AllowPreRelease { get; set; }
}
