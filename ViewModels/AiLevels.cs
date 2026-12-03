using MulticlassRace.Common;

namespace MulticlassRace.ViewModels;

/// <summary>
/// The named AI difficulty and aggression levels. Assetto Corsa only knows numbers (AI_LEVEL and
/// AI_AGGRESSION, 0-100), so each name stands for one of them and the number is shown next to it.
/// </summary>
public static class AiLevels
{
    private static readonly (string Key, int Value)[] DifficultyKeys =
    {
        ("legend", 100),
        ("professional", 95),
        ("hard", 90),
        ("medium", 80),
        ("easy", 70)
    };

    private static readonly (string Key, int Value)[] AggressionKeys =
    {
        ("hard", 80),
        ("normal", 50),
        ("easy", 20)
    };

    /// <summary>Named in the current language, so read it each time rather than keeping it.</summary>
    public static IReadOnlyList<(string Name, int Value)> Difficulty => Named(DifficultyKeys);

    public static IReadOnlyList<(string Name, int Value)> Aggression => Named(AggressionKeys);

    public static IEnumerable<SelectOption> DifficultyOptions => ToOptions(Difficulty);

    public static IEnumerable<SelectOption> AggressionOptions => ToOptions(Aggression);

    private static IReadOnlyList<(string Name, int Value)> Named((string Key, int Value)[] levels)
        => levels.Select(l => (AppText.Get("ai.level." + l.Key), l.Value)).ToList();

    private static List<SelectOption> ToOptions(IReadOnlyList<(string Name, int Value)> levels)
        => levels.Select(l => new SelectOption(l.Value.ToString(), $"{l.Name} ({l.Value})")).ToList();

    /// <summary>The name and number of a level, or just the number for a value that is not one of the named levels.</summary>
    public static string Format(IReadOnlyList<(string Name, int Value)> levels, int? value)
    {
        if (value is null)
        {
            return "—";
        }

        var match = levels.FirstOrDefault(l => l.Value == value);

        return match.Name is null ? value.Value.ToString() : $"{match.Name} ({match.Value})";
    }

    /// <summary>Left end of the strength slider: AI below this level is of no use in a race.</summary>
    public const int StrengthSliderMin = 50;

    public const int Min = 0;

    public const int Max = 100;

    public static int? Parse(string? value) => int.TryParse(value, out var number) ? number : null;

    /// <summary>Keeps a typed AI level or aggression inside the 0-100 range AC accepts; empty stays empty.</summary>
    public static int? Clamp(int? value) => value is null ? null : Math.Clamp(value.Value, Min, Max);
}
