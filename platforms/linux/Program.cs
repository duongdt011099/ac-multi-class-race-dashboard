using MulticlassRace.Platform;
using MulticlassRace.Platforms.Linux;

// Started from a menu or a file manager, the current folder is the user's home, so the program's own files are
// named explicitly.
var options = new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory };

await DashboardApp.RunAsync(options, new LinuxPlatformFactory());
