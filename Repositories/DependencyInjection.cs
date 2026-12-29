using MulticlassRace.Repositories.Abstractions;

namespace MulticlassRace.Repositories;

public static class DependencyInjection
{
    public static IServiceCollection RegisterRepositories(this IServiceCollection services)
    {
        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
        services.AddScoped<ITeamRepository, TeamRepository>();
        services.AddScoped<IClassSettingRepository, ClassSettingRepository>();
        services.AddScoped<IDriverRepository, DriverRepository>();
        services.AddScoped<IChampionshipRepository, ChampionshipRepository>();
        services.AddScoped<ISeasonRepository, SeasonRepository>();
        services.AddScoped<ISeasonPlayerRepository, SeasonPlayerRepository>();
        services.AddScoped<IRaceRepository, RaceRepository>();
        services.AddScoped<IAchievementRepository, AchievementRepository>();
        services.AddScoped<IAssettoCorsaGameConfigRepository, AssettoCorsaGameConfigRepository>();
        services.AddScoped<IPointSettingRepository, PointSettingRepository>();
        services.AddScoped<IAppUpdateStateRepository, AppUpdateStateRepository>();
        services.AddScoped<IImportedLuaResultRepository, ImportedLuaResultRepository>();
        services.AddScoped<IQuickRaceRepository, QuickRaceRepository>();
        services.AddScoped<ICareerRepository, CareerRepository>();
        return services;
    }
}