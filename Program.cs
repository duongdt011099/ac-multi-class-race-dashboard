using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MulticlassRace.Configuration;
using MulticlassRace.Data;
using MulticlassRace.Infrastructure;
using MulticlassRace.Repositories;
using MulticlassRace.Services;
using MulticlassRace.Web;
using multi_class_race_dashboard.Components;

var builder = WebApplication.CreateBuilder(args);

// A shortcut carries --open-dashboard so that starting the app from one shows the window. The sign-in
// entry deliberately does not pass it: starting in the background should not steal focus every time
// the machine boots. A copy that lost the startup race already asked the running copy to show its
// window before it exited, so this only concerns the copy that actually started.
var openOnStart = args.Any(argument => string.Equals(argument, "--open-dashboard", StringComparison.OrdinalIgnoreCase));

// The app also starts when you sign in, so a shortcut click is usually a second copy. It asks the
// running copy to show its window and steps aside. Checked before the host is built, so a duplicate
// click never reaches the database.
//
// For trying the online lobby on one PC, Dashboard:AllowMultipleInstances (appsettings.json, or
// --Dashboard:AllowMultipleInstances=true on the command line) lets extra copies start instead. Each gets
// its own number, preferences and log; see AppInstance.
var allowMultiple = builder.Configuration.GetValue<bool>(AppInstance.AllowMultipleSetting);
using var instance = allowMultiple ? DashboardInstance.TryClaimNext() : DashboardInstance.TryClaimOrHandOver();

if (instance is null)
{
    return;
}

AppInstance.Set(instance.Number);

// An extra copy is only ever started by hand to test with, so it shows its window rather than hiding in the tray.
if (AppInstance.IsSecondary)
{
    openOnStart = true;
}

// The dashboard is reachable only from its own window. The server must listen on a local port, so
// every request has to carry this secret, which only that window is given.
var accessToken = new AppAccessToken();
builder.Services.AddSingleton(accessToken);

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

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();

    // The Lua app always saves results to the default folder now, so a folder chosen in older versions is dropped.
    await db.AssettoCorsaGameConfigs.Where(c => c.LuaResultPath != "")
        .ExecuteUpdateAsync(s => s.SetProperty(c => c.LuaResultPath, ""));
}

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
        openOnStart);

    if (tray is null)
    {
        throw new InvalidOperationException("The dashboard window could not be created, so there is no way to open the dashboard.");
    }

    // Registered only now so that a request sent by a second copy during startup is held and then
    // delivered, rather than dropped before there is a window to show.
    instance.ListenForShowRequests(tray.ShowDashboard);

    await app.WaitForShutdownAsync();
}
catch (Exception ex)
{
    StartupFailure.Report(app.Services, ex);
}
