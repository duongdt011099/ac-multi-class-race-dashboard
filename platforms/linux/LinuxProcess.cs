using System.Diagnostics;

namespace MulticlassRace.Platforms.Linux;

/// <summary>Starting other programs, and looking at the ones that run.</summary>
internal static class LinuxProcess
{
    // Set by the AppImage for the dashboard itself. Other programs would load the wrong libraries, or take
    // themselves for part of it.
    private static readonly string[] OwnVariables = ["LD_LIBRARY_PATH", "APPDIR", "APPIMAGE", "ARGV0", "OWD"];

    public static ProcessStartInfo CreateStartInfo(string fileName, params IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(fileName) { UseShellExecute = false };

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        foreach (var variable in OwnVariables)
        {
            info.Environment.Remove(variable);
        }

        return info;
    }

    /// <summary>Starts a helper that may not be installed. Nothing waits for it.</summary>
    public static bool TryStart(string fileName, params IEnumerable<string> arguments)
    {
        try
        {
            using var process = Process.Start(CreateStartInfo(fileName, arguments));
            return process is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// The first word of the command line of every running process. Wine puts the Windows path of the program
    /// there ("Z:\games\acs.exe"). The kernel's own name for a process is no use for that: it is cut off after
    /// 15 characters, and a program can change it.
    /// </summary>
    public static IEnumerable<string> RunningCommands()
    {
        foreach (var directory in ProcessDirectories())
        {
            string command;

            try
            {
                var line = File.ReadAllText(Path.Combine(directory, "cmdline"));
                command = line.Split('\0', 2)[0];

                if (command.Length == 0 || IsZombie(directory))
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ended while being read, or belongs to someone else.
                continue;
            }

            yield return command;
        }
    }

    public static bool IsRunning(string kernelName)
    {
        foreach (var directory in ProcessDirectories())
        {
            try
            {
                if (File.ReadAllText(Path.Combine(directory, "comm")).Trim() == kernelName && !IsZombie(directory))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ended while being read.
            }
        }

        return false;
    }

    private static IEnumerable<string> ProcessDirectories() =>
        Directory.EnumerateDirectories("/proc").Where(directory => Path.GetFileName(directory).All(char.IsAsciiDigit));

    // "pid (name) S ...", where the name itself can contain brackets and spaces.
    private static bool IsZombie(string directory)
    {
        var stat = File.ReadAllText(Path.Combine(directory, "stat"));
        var end = stat.LastIndexOf(')');

        return end >= 0 && stat.AsSpan(end + 1).TrimStart().StartsWith("Z");
    }
}
