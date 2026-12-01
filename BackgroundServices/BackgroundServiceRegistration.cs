namespace MulticlassRace.BackgroundServices;

public static class BackgroundServiceRegistration
{
    public static IServiceCollection AddBackgroundServices(this IServiceCollection services)
    {
        // Also a singleton in its own right: the update dialog asks it to check on demand.
        services.AddSingleton<UpdateCheckWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<UpdateCheckWorker>());

        // Extra copies started to test online lobbies share the database and the result folder with the
        // first copy; importing and sweeping the same files twice would race, so they leave it to it.
        if (!MulticlassRace.Infrastructure.AppInstance.IsSecondary)
        {
            services.AddHostedService<LuaResultImportWorker>();
            services.AddHostedService<LuaResultCleanupService>();
        }

        return services;
    }
}
