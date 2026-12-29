using System.Text.RegularExpressions;
using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>Finds the installed car or track that stands in for a real one, by words in its folder id or name.</summary>
public static class CareerContentMatcher
{
    public static string? FindCar(CareerModel model, IReadOnlyList<CarOptionModel> cars)
        => Find(model.Keywords, cars, c => c.CarId, c => c.DisplayName)?.CarId;

    /// <summary>
    /// The career class a car says it belongs to, or null. Whole words only: "#GTE-GT3" also marks GT2 cars,
    /// "#Hypercars" road cars, and a road-going 911 GT3 has GT3 in its name.
    /// </summary>
    public static CareerClass? ClassOf(CarOptionModel car)
    {
        var tags = car.Tags.Select(t => t.TrimStart('#')).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (tags.Contains("street"))
        {
            return null;
        }

        bool Is(params string[] words) => words.Any(word => tags.Contains(word)
            || Regex.IsMatch($"{car.CarId} {car.DisplayName}", $"(?<![a-z0-9]){word}(?![a-z0-9])", RegexOptions.IgnoreCase));

        return Is("hypercar", "lmh", "lmdh", "gtp") ? CareerClass.Hypercar
            : Is("lmp2") ? CareerClass.Lmp2
            : Is("gt3", "lmgt3", "gtd") && !Is("cup") ? CareerClass.Gt3
            : null;
    }

    public static string? FindTrack(string circuit, IReadOnlyList<TrackOptionModel> tracks)
        => CareerCatalog.Circuits.TryGetValue(circuit, out var keywords)
            ? Find(keywords, tracks, t => t.TrackId, t => t.DisplayName)?.TrackId
            : null;

    /// <summary>Blank (the default layout) when the track has one, otherwise the most race-like layout.</summary>
    public static string? FindLayout(IReadOnlyCollection<TrackLayoutOptionModel> layouts)
    {
        if (!RaceFormRules.RequiresLayout(layouts))
        {
            return null;
        }

        string[] preferred = ["endurance", "24", "wec", "imsa", "gp", "grand", "full", "main", "international"];

        return preferred
            .Select(word => layouts.FirstOrDefault(l => Contains(l.LayoutId, word) || Contains(l.DisplayName, word)))
            .FirstOrDefault(l => l is not null)?.LayoutId ?? layouts.First().LayoutId;
    }

    private static T? Find<T>(string[] keywords, IReadOnlyList<T> options, Func<T, string> id, Func<T, string> name) where T : class
    {
        foreach (var keyword in keywords)
        {
            var match = options.FirstOrDefault(o => string.Equals(id(o), keyword, StringComparison.OrdinalIgnoreCase))
                ?? options.FirstOrDefault(o => Contains(id(o), keyword))
                ?? options.FirstOrDefault(o => Contains(name(o), keyword.Replace('_', ' ')));

            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static bool Contains(string? text, string word) => text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
}
