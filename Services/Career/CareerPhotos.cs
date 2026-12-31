using System.Text.Json;

namespace MulticlassRace.Services.Career;

/// <summary>Who took a driver's photo and under which licence it may be shown.</summary>
public sealed record CareerPhoto(string Name, string File, string Author, string Licence, string? LicenceUrl, string Source);

/// <summary>The photos of real drivers in wwwroot/images/drivers. Whoever has none gets a neutral picture.</summary>
public static class CareerPhotos
{
    private const string Folder = "images/drivers/";

    public const string Unknown = Folder + "unknown.svg";

    private static readonly Dictionary<string, CareerPhoto> Photos = Load();

    public static CareerPhoto? Find(string name) => Photos.GetValueOrDefault(name);

    public static string Url(string name) => Find(name) is { } photo ? Folder + photo.File : Unknown;

    private static Dictionary<string, CareerPhoto> Load()
    {
        using var stream = typeof(CareerPhotos).Assembly.GetManifestResourceStream("driver-photos.json");
        var photos = stream is null ? null : JsonSerializer.Deserialize<List<CareerPhoto>>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        return (photos ?? []).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }
}
