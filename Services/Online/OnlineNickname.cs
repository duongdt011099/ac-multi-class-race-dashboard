using System.Text.RegularExpressions;

namespace MulticlassRace.Services.Online;

/// <summary>
/// The name a driver races under online. It is kept apart from the offline human driver, and limited to
/// characters that are safe to write into Assetto Corsa's ini files later, when the race itself runs
/// online.
/// </summary>
public static partial class OnlineNickname
{
    public const int MinLength = 2;

    public const int MaxLength = 24;

    [GeneratedRegex(@"^[A-Za-z0-9 _.\-]+$")]
    private static partial Regex AllowedCharacters();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex RepeatedSpaces();

    /// <summary>Trims the name and folds runs of spaces into one.</summary>
    public static string Normalize(string? name) => RepeatedSpaces().Replace((name ?? string.Empty).Trim(), " ");

    /// <summary>Null when <paramref name="name"/> can be used as it is after <see cref="Normalize"/>.</summary>
    public static string? Validate(string? name)
    {
        var value = Normalize(name);

        if (value.Length == 0)
        {
            return "Type a nickname.";
        }

        if (value.Length < MinLength || value.Length > MaxLength)
        {
            return $"A nickname is {MinLength} to {MaxLength} characters long.";
        }

        if (!AllowedCharacters().IsMatch(value))
        {
            return "Use letters, digits, spaces and _ - . only.";
        }

        return null;
    }
}
