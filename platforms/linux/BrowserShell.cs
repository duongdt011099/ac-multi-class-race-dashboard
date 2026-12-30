using System.Collections.Concurrent;
using System.Security.Cryptography;
using MulticlassRace.Platform;
using MulticlassRace.Web;

namespace MulticlassRace.Platforms.Linux;

/// <summary>
/// Lets the user's own browser in. The server answers only requests with the secret cookie, and a browser cannot
/// be handed a cookie from outside, so it is opened with a link that exchanges a key for it. A key works once and
/// for a short time: the link ends up in the browser's history, and is briefly visible to other programs.
/// </summary>
internal sealed class BrowserSignIn
{
    private const string OpenPath = "/open";
    private const string AllowedHost = "127.0.0.1";

    private static readonly TimeSpan KeyLifetime = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, (DateTime ExpiresUtc, string Page)> _keys = new();

    /// <param name="page">The page to land on. Kept here rather than in the link, so a link cannot lead elsewhere.</param>
    public string CreateLink(string dashboardUrl, string page)
    {
        foreach (var old in _keys.Where(key => key.Value.ExpiresUtc < DateTime.UtcNow))
        {
            _keys.TryRemove(old.Key, out _);
        }

        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _keys[key] = (DateTime.UtcNow + KeyLifetime, page);

        return $"{dashboardUrl.TrimEnd('/')}{OpenPath}?key={key}";
    }

    public void Use(IApplicationBuilder app, AppAccessToken accessToken) => app.Use(async (context, next) =>
    {
        if (context.Request.Path != OpenPath || context.Request.Host.Host != AllowedHost)
        {
            await next(context);
            return;
        }

        string page;

        if (_keys.TryRemove(context.Request.Query["key"].ToString(), out var entry) && entry.ExpiresUtc >= DateTime.UtcNow)
        {
            page = entry.Page;
            context.Response.Cookies.Append(AppAccessToken.CookieName, accessToken.Value, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Path = "/"
            });
        }
        else if (accessToken.Matches(context.Request.Cookies[AppAccessToken.CookieName]))
        {
            // The same link opened again, in a browser that is already in.
            page = "/";
        }
        else
        {
            // Like everything else without the secret: not even an admission that something is here.
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Redirect(page);
    });
}

/// <summary>
/// Shows the dashboard in the default browser. Closing the tab leaves the app running, so results are still
/// imported; starting the app again opens a new tab, and the page has a button to quit.
/// </summary>
internal sealed class BrowserShell(string dashboardUrl, BrowserSignIn signIn, LinuxFolders folders, ILogger<BrowserShell> logger) : IDashboardShell
{
    private string SetupSeenPath => Path.Combine(folders.Data, "setup-seen");

    public void ShowDashboard()
    {
        // The very first time, the setup page shows whether the game, Proton and the in-game app are in order.
        var link = signIn.CreateLink(dashboardUrl, File.Exists(SetupSeenPath) ? "/" : "/gameconfig");

        // Only to a terminal, never to the log file: it lets a browser in.
        Console.WriteLine($"Dashboard: {link}");

        if (!LinuxProcess.TryStart("xdg-open", link))
        {
            logger.LogWarning("xdg-open is not installed, so no browser was opened. Start the dashboard from a terminal to get its address.");
            return;
        }

        try
        {
            File.WriteAllText(SetupSeenPath, string.Empty);
        }
        catch (IOException ex)
        {
            logger.LogDebug(ex, "The setup page will be shown again next time.");
        }
    }

    public void Dispose()
    {
    }
}

/// <summary>Nothing to look at until the browser opens; a terminal gets the same messages.</summary>
internal sealed class ConsoleStartupScreen : IStartupScreen
{
    private string? _last;

    public void Report(string status, int? percent = null, string? detail = null)
    {
        if (status != _last)
        {
            Console.WriteLine(_last = status);
        }
    }

    public void Reveal()
    {
    }

    public void Dispose()
    {
    }
}
