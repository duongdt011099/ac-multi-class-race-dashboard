using System.Diagnostics;

using MulticlassRace.Services.AssettoCorsa;

namespace MulticlassRace.Platforms.Windows;

public sealed class WindowsSteamStatusService : ISteamStatusService
{
    public bool IsRunning()
    {
        var processes = Process.GetProcessesByName("steam");

        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }
}
