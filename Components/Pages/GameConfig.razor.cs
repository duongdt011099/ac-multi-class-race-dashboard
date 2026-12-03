using Microsoft.AspNetCore.Components;
using MulticlassRace.Services.AssettoCorsa;

namespace multi_class_race_dashboard.Components.Pages;

/// <summary>
/// Read-only: shows where the game was found. It is no longer in the menu; it is only reached when the
/// game folder is missing, which is when the gate redirects here.
/// </summary>
public partial class GameConfig
{
    [Inject] private AssettoCorsaPathResolver PathResolver { get; set; } = default!;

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
        var location = await PathResolver.GetAsync();
        gameFolder = location.Path;
        source = location.Source;
    }
}
