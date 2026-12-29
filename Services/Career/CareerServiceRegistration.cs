namespace MulticlassRace.Services.Career;

public static class CareerServiceRegistration
{
    public static IServiceCollection AddCareerServices(this IServiceCollection services)
    {
        services.AddScoped<ICareerService, CareerService>();
        services.AddScoped<ICareerLauncher, CareerLauncher>();

        // Singleton so a result imported in the background reaches whichever page is open.
        services.AddSingleton<CareerChangeNotifier>();

        return services;
    }
}
