using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MulticlassRace.Services.Preferences;

public interface IPreferencesStore
{
    AppPreferences Current { get; }

    /// <summary>The language the pages are drawn in: the chosen one, or the Windows one when following the system.</summary>
    AppLanguage Language { get; }

    /// <summary>True when no language was picked and the Windows display language is used.</summary>
    bool FollowsSystem { get; }

    /// <summary>The closest supported language to the Windows display language.</summary>
    AppLanguage SystemLanguage { get; }

    /// <summary>Saves the choices to disk and makes them current. The language takes effect on the next page load.</summary>
    void Save(AppPreferences preferences);
}

/// <summary>
/// Keeps the chosen language in <c>preferences.json</c> next to the executable. A file rather than a
/// database row, so the page can be drawn in the right language before anything else is read,
/// and so a restored database backup never changes how the app looks. A missing or broken file means
/// "first run": follow the Windows display language. The dashboard has one theme: dark.
/// </summary>
public sealed class PreferencesStore : IPreferencesStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;
    private readonly ILogger<PreferencesStore> _logger;
    private readonly Lock _gate = new();
    private AppPreferences _current;

    // The user's Windows display language. Read when the store is built, at startup, before the request
    // middleware sets the UI culture to the chosen language; InstalledUICulture would be the language Windows
    // was installed in, which is not always the one the user reads.
    public PreferencesStore(ILogger<PreferencesStore> logger)
        : this(Path.Combine(Infrastructure.AppPaths.DataDirectory, "preferences.json"), CultureInfo.CurrentUICulture, logger)
    {
    }

    internal PreferencesStore(string path, CultureInfo systemCulture, ILogger<PreferencesStore> logger)
    {
        _path = path;
        _logger = logger;
        SystemLanguage = SupportedLanguages.Resolve(systemCulture);
        _current = Load();
    }

    public AppLanguage SystemLanguage { get; }

    public AppPreferences Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public bool FollowsSystem => Current.Language == SupportedLanguages.SystemCode;

    public AppLanguage Language => SupportedLanguages.Find(Current.Language) ?? SystemLanguage;

    public void Save(AppPreferences preferences)
    {
        var normalized = preferences with { Language = Normalize(preferences.Language) };

        lock (_gate)
        {
            _current = normalized;

            try
            {
                // Written beside the target and moved over it, so a crash mid-write never leaves half a file.
                var temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(normalized, Options));
                File.Move(temp, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still applied for this run; it just will not survive a restart.
                _logger.LogWarning(ex, "Preferences could not be saved to {Path}.", _path);
            }
        }
    }

    private static string Normalize(string? language) =>
        SupportedLanguages.Find(language)?.Code ?? SupportedLanguages.SystemCode;

    private AppPreferences Load()
    {
        var fallback = AppPreferences.Default;

        try
        {
            if (!File.Exists(_path))
            {
                return fallback;
            }

            var stored = JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(_path), Options);

            if (stored is null)
            {
                return fallback;
            }

            return stored with
            {
                Language = Normalize(stored.Language)
            };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Preferences file {Path} could not be read; using defaults.", _path);
            return fallback;
        }
    }
}
