using System.Text.RegularExpressions;

namespace MulticlassRace.ViewModels;

public enum LogoShape { Shield, Circle, Hexagon, Diamond, Square }

public enum LogoPattern { Plain, Split, Stripe, Sash, Chevron, Checks }

public enum LogoSymbol { Initials, Star, Bolt, Crown, Arrows, Wheel, Flag, Wings }

/// <summary>
/// The career team's logo: a design drawn by <c>CareerCrest</c>, or an uploaded picture. The design is kept next to
/// a picture, because its colours are also the team's colours on the career pages.
/// </summary>
public sealed partial record CareerLogo
{
    public const int MaxInitials = 3;

    /// <summary>The uploaded picture belongs to the one career, so a new upload replaces the last.</summary>
    public static readonly Guid UploadId = new("c4a3e200-0000-4000-8000-000000000001");

    /// <summary>Main, second and symbol colour.</summary>
    public static IReadOnlyList<(string Base, string Accent, string Detail)> Palettes { get; } =
    [
        ("#e10600", "#16161c", "#ffffff"),
        ("#0b2a6f", "#00a3e0", "#ffffff"),
        ("#0f5132", "#c9a227", "#ffffff"),
        ("#ff7a00", "#10243e", "#ffffff"),
        ("#17171b", "#ffd400", "#ffffff"),
        ("#5b21b6", "#ec4899", "#ffffff"),
        ("#f2f2f2", "#e10600", "#111111"),
        ("#0e7490", "#111827", "#a7f3d0")
    ];

    public LogoShape Shape { get; init; } = LogoShape.Shield;

    public LogoPattern Pattern { get; init; } = LogoPattern.Sash;

    public LogoSymbol Symbol { get; init; } = LogoSymbol.Initials;

    /// <summary>Blank takes the first letters of the team name.</summary>
    public string? Initials { get; init; }

    public string Base { get; init; } = Palettes[0].Base;

    public string Accent { get; init; } = Palettes[0].Accent;

    public string Detail { get; init; } = Palettes[0].Detail;

    /// <summary>Address of the uploaded picture; null shows the design.</summary>
    public string? ImageUrl { get; init; }

    public string InitialsFor(string? teamName)
    {
        if (!string.IsNullOrWhiteSpace(Initials))
        {
            return Shorten(Initials);
        }

        var words = (teamName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return words.Length switch
        {
            0 => "GT",
            1 => Shorten(words[0], 2),
            _ => Shorten(string.Concat(words.Select(w => Shorten(w, 1))))
        };
    }

    public CareerLogo WithPalette((string Base, string Accent, string Detail) palette)
        => this with { Base = palette.Base, Accent = palette.Accent, Detail = palette.Detail };

    /// <summary>A random design. The initials stay, and any picture is dropped so the design shows.</summary>
    public CareerLogo Shuffle(Random random) => (this with
    {
        Shape = Pick<LogoShape>(random),
        Pattern = Pick<LogoPattern>(random),
        Symbol = Pick<LogoSymbol>(random),
        ImageUrl = null
    }).WithPalette(Palettes[random.Next(Palettes.Count)]);

    /// <summary>Colours end up in a style attribute, so anything but #rrggbb keeps the old colour.</summary>
    public static string ColorOr(string? value, string fallback)
        => value is not null && HexColor().IsMatch(value) ? value : fallback;

    /// <summary>By visible character, so an accented letter or an emoji is never cut in half.</summary>
    private static string Shorten(string value, int length = MaxInitials)
    {
        var text = new System.Globalization.StringInfo(value.Trim());
        return text.SubstringByTextElements(0, Math.Min(length, text.LengthInTextElements)).ToUpperInvariant();
    }

    private static T Pick<T>(Random random) where T : struct, Enum
    {
        var values = Enum.GetValues<T>();
        return values[random.Next(values.Length)];
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();
}
