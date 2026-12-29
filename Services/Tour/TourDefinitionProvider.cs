using System.Globalization;
using System.Text.Json;
using MulticlassRace.Services.Preferences;

namespace MulticlassRace.Services.Tour;

public interface ITourDefinitionProvider
{
    /// <summary>Reads the tour script, or returns null when it is missing or unusable.</summary>
    /// <param name="script">The file name without extension; the main tour when left out.</param>
    Task<TourDefinition?> LoadAsync(string? script = null);
}

/// <summary>
/// Loads the tour from a JSON file next to the executable. The file is read on every call, so editing
/// it takes effect the next time the tour starts without rebuilding anything.
/// </summary>
public sealed class TourDefinitionProvider : ITourDefinitionProvider
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _path;
    private readonly ILogger<TourDefinitionProvider> _logger;

    public TourDefinitionProvider(ILogger<TourDefinitionProvider> logger)
        : this(Path.Combine(AppContext.BaseDirectory, "Tour", "tour-steps.json"), logger)
    {
    }

    internal TourDefinitionProvider(string path, ILogger<TourDefinitionProvider> logger)
    {
        _path = path;
        _logger = logger;
    }

    public async Task<TourDefinition?> LoadAsync(string? script = null)
    {
        var path = script is null ? _path : Path.Combine(Path.GetDirectoryName(_path)!, script + ".json");

        try
        {
            if (!File.Exists(path))
            {
                _logger.LogWarning("Tour script {Path} was not found; the guided tour is unavailable.", path);
                return null;
            }

            TourDefinition? definition;

            await using (var stream = File.OpenRead(path))
            {
                definition = await JsonSerializer.DeserializeAsync<TourDefinition>(stream, Options);
            }

            if (definition is not null)
            {
                await ApplyTranslationAsync(definition, path);
            }

            return Validate(definition, path);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A hand-edited file may be broken; the tour is a nicety, so say why in the log and move on.
            _logger.LogWarning(ex, "Tour script {Path} could not be read; the guided tour is unavailable.", path);
            return null;
        }
    }

    /// <summary>
    /// Lays the current language's text over the English script: <c>tour-steps.{code}.json</c> holds only the
    /// welcome texts and each step's title and message, matched by id. Anything it lacks stays English, and a
    /// broken translation leaves the whole tour English rather than taking it away.
    /// </summary>
    private async Task ApplyTranslationAsync(TourDefinition definition, string script)
    {
        var language = SupportedLanguages.Resolve(CultureInfo.CurrentUICulture).Code;

        if (language == SupportedLanguages.English.Code)
        {
            return;
        }

        var path = Path.Combine(Path.GetDirectoryName(script)!, $"{Path.GetFileNameWithoutExtension(script)}.{language}.json");

        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            var translation = await JsonSerializer.DeserializeAsync<TourTranslation>(stream, Options);

            if (translation is null)
            {
                return;
            }

            if (translation.Welcome is { } welcome)
            {
                definition.Welcome.Title = Pick(welcome.Title, definition.Welcome.Title)!;
                definition.Welcome.Message = Pick(welcome.Message, definition.Welcome.Message)!;
                definition.Welcome.StartLabel = Pick(welcome.StartLabel, definition.Welcome.StartLabel)!;
                definition.Welcome.DeclineLabel = Pick(welcome.DeclineLabel, definition.Welcome.DeclineLabel)!;
            }

            foreach (var step in definition.Steps)
            {
                if (translation.Steps.TryGetValue(step.Id, out var text))
                {
                    step.Title = Pick(text.Title, step.Title);
                    step.Message = Pick(text.Message, step.Message)!;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Tour translation {Path} could not be read; the tour is shown in English.", path);
        }

        static string? Pick(string? translated, string? english) => string.IsNullOrWhiteSpace(translated) ? english : translated;
    }

    private TourDefinition? Validate(TourDefinition? definition, string path)
    {
        if (definition is null)
        {
            return null;
        }

        // Drop steps that cannot be shown rather than refusing the whole tour.
        definition.Steps = definition.Steps
            .Where(step => !string.IsNullOrWhiteSpace(step.Message))
            .ToList();

        if (definition.Steps.Count == 0)
        {
            _logger.LogWarning("Tour script {Path} has no usable steps; the guided tour is unavailable.", path);
            return null;
        }

        return definition;
    }
}
