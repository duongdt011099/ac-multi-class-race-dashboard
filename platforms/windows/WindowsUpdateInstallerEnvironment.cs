using System.Diagnostics;
using Microsoft.Win32;
using MulticlassRace.Platform;
using MulticlassRace.Services.Updates;

namespace MulticlassRace.Platforms.Windows;

public sealed class WindowsUpdateInstallerEnvironment(IGameProcessMonitor game) : IUpdateInstallerEnvironment
{
    public bool IsGameRunning() => game.IsGameRunning();

    public bool HasLegacyService()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\EnduranceRace");
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    public void Launch(string installerPath, string arguments)
    {
        Process.Start(new ProcessStartInfo(installerPath, arguments) { UseShellExecute = true })?.Dispose();
    }
}
