using MulticlassRace.Platform;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Localization;

namespace MulticlassRace.Platforms.Linux;

/// <summary>What the setup page shows and does: the part of an installer that an AppImage does not have.</summary>
internal sealed class LinuxGameSetup(
    AssettoCorsaPathResolver pathResolver,
    LinuxGamePaths paths,
    LinuxFolders folders,
    IGameProcessMonitor game,
    LuaAppInstaller luaApp) : IGameSetup
{
    public bool HasMenuEntry => File.Exists(DesktopEntry.MenuPath(folders));

    public void AddMenuEntry() => DesktopEntry.Write(DesktopEntry.MenuPath(folders), folders);

    public void RemoveMenuEntry() => File.Delete(DesktopEntry.MenuPath(folders));

    public async Task InstallLuaAppAsync()
    {
        var gameFolder = (await pathResolver.GetAsync()).Path ?? throw new InvalidOperationException(AppText.Get("err.gameFolder"));

        if (game.IsGameRunning())
        {
            throw new InvalidOperationException(AppText.Get("check.luaRunning"));
        }

        luaApp.Install(gameFolder);
    }

    public async Task<IReadOnlyList<GameSetupCheck>> CheckAsync()
    {
        if ((await pathResolver.GetAsync()).Path is not { } gameFolder)
        {
            return [Check("game", GameSetupState.Missing, AppText.Get("check.gameMissing"))];
        }

        var checks = new List<GameSetupCheck> { Check("game", GameSetupState.Ok, gameFolder) };

        if (paths.Proton is not { } proton)
        {
            checks.Add(Check("prefix", GameSetupState.Missing, AppText.Get("check.prefixMissing")));
        }
        else
        {
            checks.Add(proton.Steam.IsSandboxed
                ? Check("steam", GameSetupState.Warning, AppText.Get("check.steamPackaged", proton.Steam.Root))
                : Check("steam", GameSetupState.Ok, proton.Steam.Root));
            checks.Add(Check("prefix", GameSetupState.Ok, proton.CompatDataPath));
            checks.Add(proton.ProtonPath is { } protonPath
                ? Check("proton", GameSetupState.Ok, protonPath)
                : Check("proton", GameSetupState.Missing, AppText.Get("err.noProton")));
            checks.Add(paths.DocumentsDirectory is { } documents
                ? Check("documents", GameSetupState.Ok, documents)
                : Check("documents", GameSetupState.Missing, AppText.Get("err.noDocuments")));
        }

        var hasShadersPatch = File.Exists(GameFiles.Combine(gameFolder, "dwrite.dll")) && Directory.Exists(GameFiles.Combine(gameFolder, "extension"));

        checks.Add(hasShadersPatch
            ? Check("csp", GameSetupState.Ok, GameFiles.Combine(gameFolder, "extension"))
            : Check("csp", GameSetupState.Warning, AppText.Get("check.cspMissing")));

        checks.Add(luaApp.GetState(gameFolder) switch
        {
            LuaAppState.Current => Check("lua", GameSetupState.Ok, GameFiles.Combine(gameFolder, "apps", "lua", "Multi_Class")),
            LuaAppState.Different => Check("lua", GameSetupState.Warning, AppText.Get("check.luaOutdated")),
            _ => Check("lua", GameSetupState.Missing, AppText.Get("check.luaMissing"))
        });

        return checks;
    }

    private static GameSetupCheck Check(string name, GameSetupState state, string detail) => new(AppText.Get($"check.{name}"), state, detail);
}
