using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MulticlassRace.Configuration;
using MulticlassRace.Data;
using MulticlassRace.Infrastructure;
using MulticlassRace.Repositories;
using MulticlassRace.Services;
using MulticlassRace.Services.Localization;
using MulticlassRace.Services.Preferences;
using MulticlassRace.Services.Updates;
using MulticlassRace.Web;
using multi_class_race_dashboard.Components;

var builder = WebApplication.CreateBuilder(args);

// Every start opens the dashboard window, also the one at sign-in. Shortcuts carry --open-dashboard and
// the sign-in entry does not, which only tells the two apart: right after sign-in the network is often
// not up yet, so that start gives the update check a little longer.
var startedAtSignIn = !args.Any(argument => string.Equals(argument, "--open-dashboard", StringComparison.OrdinalIgnoreCase));

// The app also starts when you sign in, so a shortcut click is usually a second copy. It asks the
// running copy to show its window and steps aside. Checked before the host is built, so a duplicate
// click never reaches the database.
using var instance = DashboardInstance.TryClaimOrHandOver();

if (instance is null)
{
    return;
}

// The dashboard is reachable only from its own window. The server must listen on a local port, so
// every request has to carry this secret, which only that window is given.
var accessToken = new AppAccessToken();
builder.Services.AddSingleton(accessToken);

// What closing the window does and whether the app starts at sign-in. The sign-in entry is refreshed on
// every start, so it follows the executable if the install folder moved; never from a development
// build, which would point the real entry at the build output.
var desktopSettings = new DesktopSettings();

if (!builder.Environment.IsDevelopment())
{
    desktopSettings.SyncStartWithWindows();
}
builder.Services.AddSingleton<IDesktopSettings>(desktopSettings);

// Shown at once, before anything slow, also at sign-in so the update check is visible. It closes once
// the dashboard window opens.
using var splash = SplashScreen.Start(visible: true);

// Added after the guard so a duplicate click does not fight over the log file.
builder.Logging.AddProvider(new FileLoggerProvider(AppPaths.LogFilePath));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.RegisterDbContext(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.RegisterRepositories();
builder.Services.RegisterServices(builder.Configuration);

var app = builder.Build();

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

// Updating is required, at startup only: a newer release is installed before the dashboard opens. A
// development build is never replaced by a release.
if (args.Any(argument => string.Equals(argument, "--update-demo", StringComparison.OrdinalIgnoreCase)))
{
    // Shows what an update at startup looks like, without one being available. Installs nothing.
    await StartupUpdater.RunDemoAsync(splash);
}
else if (!app.Environment.IsDevelopment())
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

    // The window is the only way in, and it lives on the tray thread. The tray icon is also how the
    // window is shown again after being closed, and how the app is exited.
    using var tray = DashboardTray.Start(
        app.Services.GetRequiredService<ILogger<DashboardTray>>(),
        app.Lifetime,
        dashboardUrl,
        accessToken,
        desktopSettings);

    if (tray is null)
    {
        throw new InvalidOperationException("The dashboard window could not be created, so there is no way to open the dashboard.");
    }

    // Registered only now so that a request sent by a second copy during startup is held and then
    // delivered, rather than dropped before there is a window to show.
    instance.ListenForShowRequests(tray.ShowDashboard);

    // The dashboard window is open now.
    splash.Dispose();

    await app.WaitForShutdownAsync();
}
catch (Exception ex)
{
    splash.Dispose();
    StartupFailure.Report(app.Services, ex);
}
