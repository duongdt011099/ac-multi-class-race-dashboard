using Microsoft.AspNetCore.Components;
using multi_class_race_dashboard.Components.Shared;
using MulticlassRace.Platform;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.ViewModels;

namespace multi_class_race_dashboard.Components.Pages;

/// <summary>
/// Shows where the game was found. It is not in the menu; it is reached when the game folder is missing, which
/// is when the gate redirects here. On a platform without an installer (<see cref="IGameSetup"/>) it is also
/// the setup page: it checks what the game needs, and the folder can be chosen here.
/// </summary>
public partial class GameConfig
{
    [Inject] private AssettoCorsaPathResolver PathResolver { get; set; } = default!;

    [Inject] private IAssettoCorsaGameConfigService ConfigService { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private IGameSetup? Setup => Services.GetService<IGameSetup>();

    private FolderPicker? folderPicker;
    private IReadOnlyList<GameSetupCheck> checks = [];
    private bool isBusy;
    private string? gameFolder;
    private AssettoCorsaPathSource source;

    private string GameFolderSourceText => source switch
    {
        AssettoCorsaPathSource.Installer => L["gameConfig.source.installer"],
        AssettoCorsaPathSource.Saved => L["gameConfig.source.saved"],
        AssettoCorsaPathSource.AutoDetected => L["gameConfig.source.auto"],
        _ => L["gameConfig.source.none"]
    };

    protected override async Task OnInitializedAsync()
    {
        await ReadLocationAsync();
    }

    private async Task ReadLocationAsync()
    {
        // With a setup page the answer can change while the app runs; an installer's cannot.
        var location = Setup is null ? await PathResolver.GetAsync() : await PathResolver.RefreshAsync();
        gameFolder = location.Path;
        source = location.Source;

        if (Setup is not null)
        {
            checks = await Setup.CheckAsync();
        }
    }

    private static string StateIcon(GameSetupState state) => state switch
    {
        GameSetupState.Ok => "bi-check-circle-fill",
        GameSetupState.Warning => "bi-exclamation-triangle-fill",
        _ => "bi-x-circle-fill"
    };

    private async Task UseFolderAsync(string? folder)
    {
        if (!AssettoCorsaPathResolver.IsUsable(folder))
        {
            Toast.Show(L["gameSetup.notGameFolder"], isError: true);
            return;
        }

        await TryAsync(async () =>
        {
            var config = await ConfigService.GetAsync() ?? new AssettoCorsaGameConfigModel();
            config.GamePath = folder!;
            await ConfigService.SaveAsync(config);
            await ReadLocationAsync();
        });
    }

    private async Task InstallLuaAppAsync()
    {
        isBusy = true;

        if (await TryAsync(() => Setup!.InstallLuaAppAsync()))
        {
            Toast.Show(L["gameSetup.luaInstalled"]);
        }

        isBusy = false;
        await ReadLocationAsync();
    }

    private Task ToggleMenuEntryAsync() => TryAsync(() =>
    {
        if (Setup!.HasMenuEntry)
        {
            Setup.RemoveMenuEntry();
        }
        else
        {
            Setup.AddMenuEntry();
        }

        return Task.CompletedTask;
    });
}
