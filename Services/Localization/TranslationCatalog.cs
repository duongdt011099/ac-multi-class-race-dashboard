using System.Collections.Concurrent;
using System.Text.Json;

namespace MulticlassRace.Services.Localization;

/// <summary>
/// Reads the translation files, <c>i18n/{language}.json</c> next to the executable. Files may nest objects
/// to group keys; they are flattened to dotted keys, so <c>{"nav": {"races": "Races"}}</c> is <c>nav.races</c>.
/// Each file is read once and kept for the life of the process.
/// </summary>
public sealed class TranslationCatalog
{
    private static readonly JsonDocumentOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _directory;
    private readonly ILogger<TranslationCatalog> _logger;
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public TranslationCatalog(ILogger<TranslationCatalog> logger)
        : this(Path.Combine(AppContext.BaseDirectory, "i18n"), logger)
    {
    }

    internal TranslationCatalog(string directory, ILogger<TranslationCatalog> logger)
    {
        _directory = directory;
        _logger = logger;
    }

    /// <summary>The strings for one language; empty when its file is missing or broken.</summary>
    public IReadOnlyDictionary<string, string> For(string languageCode) =>
        _cache.GetOrAdd(languageCode, Load);

    private IReadOnlyDictionary<string, string> Load(string languageCode)
    {
        var path = Path.Combine(_directory, languageCode + ".json");

        try
        {
            if (!File.Exists(path))
            {
                _logger.LogWarning("Translation file {Path} was not found; English is shown instead.", path);
                return new Dictionary<string, string>();
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path), Options);
            return Flatten(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Translation file {Path} could not be read; English is shown instead.", path);
            return new Dictionary<string, string>();
        }
    }

    public static Dictionary<string, string> Flatten(JsonElement root)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        Walk(root, prefix: null, result);
        return result;
    }

    private static void Walk(JsonElement element, string? prefix, Dictionary<string, string> result)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Walk(property.Value, prefix is null ? property.Name : $"{prefix}.{property.Name}", result);
                }
                break;

            case JsonValueKind.String when prefix is not null:
                result[prefix] = element.GetString()!;
                break;
        }
    }
}
