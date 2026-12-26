using System.Drawing;
using System.Reflection;

namespace MulticlassRace.Infrastructure;

/// <summary>The app's icon, shared by the splash screen, the dashboard window and the tray so the taskbar shows one app.</summary>
internal static class DashboardIcon
{
    private const string ResourceName = "EnduranceRace.favicon.ico";

    /// <summary>A new icon that the caller disposes; null when none can be read.</summary>
    public static Icon? Load()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);

            if (stream is not null)
            {
                return new Icon(stream, 32, 32);
            }
        }
        catch
        {
            // Fall through to the executable's own icon.
        }

        try
        {
            if (Environment.ProcessPath is { } path)
            {
                return Icon.ExtractAssociatedIcon(path);
            }
        }
        catch
        {
        }

        return null;
    }
}
