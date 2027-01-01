using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MulticlassRace.Configuration;
using MulticlassRace.Data;
using MulticlassRace.Infrastructure;
using MulticlassRace.Repositories;
using MulticlassRace.Services;
using MulticlassRace.Services.AssettoCorsa;
using MulticlassRace.Services.Localization;
using MulticlassRace.Services.Preferences;
using MulticlassRace.Services.Updates;
using MulticlassRace.Web;
using multi_class_race_dashboard.Components;

namespace MulticlassRace.Platform;

/// <summary>
/// Runs the dashboard: the part of a program's start that is the same on every platform. What differs comes
/// from the <see cref="IPlatformFactory"/> of the program that calls this.
/// </summary>
public static class DashboardApp
{
    public static async Task RunAsync(WebApplicationOptions options, IPlatformFactory platform)
    {
        var args = options.Args ?? [];

        PlatformContext.Use(platform);
        AppPaths.UseDataDirectory(platform.DataDirectory);

        var builder = WebApplication.CreateBuilder(options);

        // Right after sign-in the network is often not up yet, so that start gives the update check a little longer.
        var startedAtSignIn = platform.StartedAtSignIn(args);

        // The app also starts when you sign in, so a shortcut click is usually a second copy. It asks the
        // running copy to show its window and steps aside. Checked before the host is built, so a duplicate
        // click never reaches the database.
        using var instance = platform.TryClaimInstance();

        if (instance is null)
        {
            return;
        }

        // The dashboard is reachable only from its own window. The server must listen on a local port, so
        // every request has to carry this secret, which only that window is given.
        var accessToken = new AppAccessToken();
        builder.Services.AddSingleton(accessToken);

        // What closing the window does and whether the app starts at sign-in.
        builder.Services.AddSingleton(platform.CreateDesktopSettings(builder.Environment.IsDevelopment()));

        // Shown at once, before anything slow, also at sign-in so the update check is visible. It closes once
        // the dashboard window opens.
        using var splash = platform.CreateStartupScreen();

        // Added after the guard so a duplicate click does not fight over the log file.
        builder.Logging.AddProvider(new FileLoggerProvider(AppPaths.LogFilePath));

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        builder.Services.RegisterDbContext(builder.Configuration, AppPaths.DatabaseDirectory(builder.Environment.ContentRootPath));
        builder.Services.RegisterRepositories();
        builder.Services.RegisterServices(builder.Configuration);
        platform.AddServices(builder.Services);

        var app = builder.Build();

        platform.UseBeforeAccessGuard(app, accessToken);

        // First, so nothing else in the pipeline ever answers a request that is not from the dashboard window.
        app.UseAppAccessGuard();
        app.UseAppUiCulture();
        AppText.Localizer = app.Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer>();

        // The startup steps below talk to the user through the splash, in the language the dashboard uses.
        CultureInfo.CurrentUICulture = app.Services.GetRequiredService<IPreferencesStore>().Language.Culture;
        splash.Report(AppText.Get("startup.loading"));

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var isFirstRun = !(await db.Database.GetAppliedMigrationsAsync()).Any();
            await db.Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<MulticlassRace.Services.Championships.IChampionshipTeamService>().SeparateLogosAsync();

            if (isFirstRun)
            {
                // A new install has no earlier version to compare with, so "What's new" waits for the first update.
                await app.Services.GetRequiredService<WhatsNewService>().MarkSeenAsync();
            }

            // The Lua app always saves results to the default folder now, so a folder chosen in older versions is dropped.
            await db.AssettoCorsaGameConfigs.Where(c => c.LuaResultPath != "")
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LuaResultPath, ""));
        }

        // Found before the background services start: the folder the game's results land in can depend on it.
        await app.Services.GetRequiredService<AssettoCorsaPathResolver>().GetAsync();

        // Updating is required, at startup only: a newer release is installed before the dashboard opens. A
        // development build is never replaced by a release.
        if (args.Any(argument => string.Equals(argument, "--update-demo", StringComparison.OrdinalIgnoreCase)))
        {
            // Shows what an update at startup looks like, without one being available. Installs nothing.
            await StartupUpdater.RunDemoAsync(splash);
        }
        else if (!app.Environment.IsDevelopment() && platform.Features.InstallsUpdates)
        {
            var updater = app.Services.GetRequiredService<StartupUpdater>();

            if (await updater.RunAsync(splash, waitForNetwork: startedAtSignIn))
            {
                // The installer is running and starts the new version when it is done.
                return;
            }
        }

        splash.Report(AppText.Get("startup.starting"));

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
            app.UseHsts();
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseAntiforgery();
        app.UseGameFolderGate();
        app.UseUploads(app.Environment);

        app.MapStaticAssets();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();
        app.MapGameContentImageEndpoints();

        try
        {
            // The port is chosen by the system, so the address only exists once Kestrel has started.
            await app.StartAsync();

            var dashboardUrl = app.Urls.First();

            // The only way in: it is given the secret the server asks for.
            using var shell = platform.StartShell(app.Services, dashboardUrl, accessToken, startedAtSignIn);

            // Registered only now so that a request sent by a second copy during startup is held and then
            // delivered, rather than dropped before there is a window to show.
            instance.ListenForShowRequests(shell.ShowDashboard);

            // The dashboard is open now.
            splash.Dispose();

            await app.WaitForShutdownAsync();
        }
        catch (Exception ex)
        {
            splash.Dispose();
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup").LogCritical(ex, "The dashboard could not start.");
            platform.ReportStartupFailure(ex);
        }
    }
}
