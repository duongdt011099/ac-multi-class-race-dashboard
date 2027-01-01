using System.Diagnostics;
using MulticlassRace.Platform;
using MulticlassRace.Services.Localization;

namespace MulticlassRace.Platforms.Windows;

public sealed class WindowsGameProcessMonitor : IGameProcessMonitor
{
    private static readonly string[] GameProcessNames = ["acs", "AssettoCorsa"];

    public bool IsGameRunning()
    {
        foreach (var name in GameProcessNames)
        {
            try
            {
                var processes = Process.GetProcessesByName(name);

                try
                {
                    if (processes.Length > 0)
                    {
                        return true;
                    }
                }
                finally
                {
                    // Enumerating processes opens handles that are only released by Dispose.
                    foreach (var process in processes)
                    {
                        process.Dispose();
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // A process can exit between the query and the enumeration; treat as not running.
            }
        }

        return false;
    }
}

public sealed class WindowsGameProcessStarter : IGameProcessStarter
{
    public Task StartAsync(string executablePath, string gameDirectory)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = gameDirectory,
            UseShellExecute = true
        });

        return process is null
            ? throw new InvalidOperationException(AppText.Get("err.gameNotStarted"))
            : Task.CompletedTask;
    }
}
