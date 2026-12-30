using System.Text.Json;
using MulticlassRace.Platform;
using MulticlassRace.Services.AssettoCorsa;

namespace MulticlassRace.Platforms.Linux;

public enum LuaAppState
{
    Current,
    Different,
    Missing
}

/// <summary>
/// Puts the in-game Lua app that came with this version into the game folder, which the installer does on
/// Windows. Only the files that ship with the dashboard are ever written or removed: the logs and settings the
/// app keeps next to them are the user's.
/// </summary>
internal sealed class LuaAppInstaller(LinuxFolders folders)
{
    /// <summary>Holds the hidden developer-mode flag, so a copy the user has is never replaced.</summary>
    private const string UserFile = "config.json";

    private static readonly string Source = Path.Combine(AppContext.BaseDirectory, "lua-app", "Multi_Class");

    /// <summary>What the last install wrote, so that files a newer version no longer has can be removed.</summary>
    private string InstalledListPath => Path.Combine(folders.Data, "lua-app-files.json");

    public LuaAppState GetState(string gameFolder)
    {
        var target = Target(gameFolder);

        if (!File.Exists(GameFiles.Combine(target, "Multi_Class.lua")))
        {
            return LuaAppState.Missing;
        }

        return ShippedFiles().Where(file => file != UserFile).All(file => HasSameContent(Path.Combine(Source, file), Locate(target, file)))
            ? LuaAppState.Current
            : LuaAppState.Different;
    }

    public void Install(string gameFolder)
    {
        var target = Target(gameFolder);
        var shipped = ShippedFiles();

        foreach (var file in shipped)
        {
            var destination = Locate(target, file);

            if ((file == UserFile && File.Exists(destination)) || HasSameContent(Path.Combine(Source, file), destination))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            // Under another name first, so that the game never finds half a file.
            var partial = destination + ".new";
            File.WriteAllBytes(partial, File.ReadAllBytes(Path.Combine(Source, file)));
            File.Move(partial, destination, overwrite: true);
        }

        foreach (var file in ReadInstalledList().Except(shipped).Where(file => file != UserFile && IsInside(target, file)))
        {
            File.Delete(Locate(target, file));
        }

        File.WriteAllText(InstalledListPath, JsonSerializer.Serialize(shipped));
    }

    private static string Target(string gameFolder) => GameFiles.Combine(gameFolder, "apps", "lua", "Multi_Class");

    private static string Locate(string target, string file) => GameFiles.Combine(target, file.Split('/'));

    private static List<string> ShippedFiles() =>
        Directory.EnumerateFiles(Source, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Source, file))
            .ToList();

    private static bool HasSameContent(string source, string destination)
    {
        var target = new FileInfo(destination);

        return target.Exists
            && target.Length == new FileInfo(source).Length
            && File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(destination));
    }

    // The list is a file in the user's home, so what it says is checked before anything is deleted.
    private static bool IsInside(string target, string file) =>
        Path.GetFullPath(Path.Combine(target, file)).StartsWith(target + "/", StringComparison.Ordinal);

    private List<string> ReadInstalledList()
    {
        try
        {
            return File.Exists(InstalledListPath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(InstalledListPath)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// Brings the Lua app up to date after the dashboard was. The two share a file format, so they have to match. Not
/// while the game runs, which would load the new files in the middle of a session.
/// </summary>
internal sealed class LuaAppUpdateWorker(
    AssettoCorsaPathResolver pathResolver,
    IGameProcessMonitor game,
    LuaAppInstaller installer,
    ILogger<LuaAppUpdateWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Comparing the files must not hold up the start.
        await Task.Yield();

        try
        {
            while (!await TryUpdateAsync())
            {
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The setup page shows that it is not installed, and can try again.
            logger.LogWarning(ex, "The in-game Lua app could not be copied into the game folder.");
        }
    }

    private async Task<bool> TryUpdateAsync()
    {
        if ((await pathResolver.GetAsync()).Path is not { } gameFolder || game.IsGameRunning())
        {
            return false;
        }

        if (installer.GetState(gameFolder) != LuaAppState.Current)
        {
            installer.Install(gameFolder);
            logger.LogInformation("The in-game Lua app was copied into {GameFolder}.", gameFolder);
        }

        return true;
    }
}
