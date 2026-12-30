using System.Windows.Forms;

namespace MulticlassRace.Infrastructure;

/// <summary>
/// Process-wide WinForms settings that only take effect before the first window is created. The splash
/// screen and the tray each run on their own thread and either can be first, so both call this.
/// </summary>
internal static class WinFormsStartup
{
    private static readonly Lock Gate = new();
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            Application.EnableVisualStyles();
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            _initialized = true;
        }
    }
}
