namespace MulticlassRace.Services.Online;

public static class OnlineServiceRegistration
{
    /// <summary>
    /// The lobby belongs to the app rather than to a page or a circuit: leaving the Online tab, or the window
    /// reloading, must not drop this dashboard out of a lobby. Hence singletons.
    /// </summary>
    public static IServiceCollection AddOnlineServices(this IServiceCollection services)
    {
        services.AddSingleton<ILanAddressProvider, LanAddressProvider>();
        services.AddSingleton<IHostNetworkCheck, HostNetworkCheck>();
        services.AddSingleton<OnlineProfileStore>();
        services.AddSingleton<IGameContentFolders, GameContentFolders>();
        services.AddSingleton<LobbyContentDownloader>(sp => new LobbyContentDownloader(
            sp.GetRequiredService<IGameContentFolders>(), sp.GetRequiredService<ILogger<LobbyContentDownloader>>()));
        services.AddSingleton<LobbyHostServer>(sp => new LobbyHostServer(
            sp.GetRequiredService<ILoggerFactory>(), sp.GetRequiredService<ILanAddressProvider>(), sp.GetRequiredService<IGameContentFolders>()));
        services.AddSingleton<ISteamIdentity, SteamIdentity>();
        services.AddSingleton<LobbyClient>(sp => new LobbyClient(
            sp.GetRequiredService<LobbyHostServer>(), sp.GetRequiredService<ILogger<LobbyClient>>(), sp.GetRequiredService<LobbyContentDownloader>(),
            sp.GetRequiredService<ISteamIdentity>()));
        services.AddSingleton<IOnlineRaceServer, OnlineRaceServer>();
        services.AddSingleton<OnlineRace>();

        return services;
    }
}
