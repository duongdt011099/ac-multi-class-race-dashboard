using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Career;

/// <summary>What a driver's 3D figure can look like. The keys are those of the models in wwwroot/models/drivers.</summary>
public static class CareerLooks
{
    public const string Bald = "bald";

    public static readonly string[] Faces = ["european", "asian", "african"];

    public static readonly string[] Hairs = ["short01", "short02", "short04", "afro01", "bob01", "long01", "ponytail01", Bald];

    public static readonly string[] HairColors = ["#15110f", "#2a1c14", "#4a2f1c", "#7a4a26", "#a5763e", "#c9a266", "#8c3b1c", "#8a8a8c"];

    private static readonly string[] MenHairs = ["short01", "short02", "short04", "short01", "short02", Bald];
    private static readonly string[] WomenHairs = ["long01", "ponytail01", "bob01"];

    private static readonly HashSet<string> Women = new(StringComparer.OrdinalIgnoreCase)
    {
        "Sheena Monk", "Lilou Wadoux", "Doriane Pin", "Rahel Frey", "Michelle Gatting", "Sarah Bovy", "Célia Martin", "Katherine Legge", "Jamie Chadwick"
    };

    private static readonly HashSet<string> EastAsia = new(StringComparer.OrdinalIgnoreCase)
    {
        "Japan", "China", "South Korea", "Korea, South", "Taiwan", "Hong Kong", "Macau", "Vietnam", "Thailand", "Singapore", "Malaysia", "Indonesia", "Philippines", "Mongolia"
    };

    private static readonly HashSet<string> SubSaharanAfrica = new(StringComparer.OrdinalIgnoreCase)
    {
        "Nigeria", "Ghana", "Kenya", "Angola", "Senegal", "Cameroon", "Ivory Coast", "Ethiopia", "Uganda", "Tanzania", "Zambia", "Mozambique", "Rwanda", "Democratic Republic of the Congo"
    };

    /// <summary>
    /// A stand-in figure for a driver the player did not design: always the same for the same name. The country only
    /// picks one of the three general faces; it is not meant as a portrait.
    /// </summary>
    public static CareerLook Of(string name, string? country)
    {
        var seed = CareerRules.Seed(name);
        var face = country is null ? Faces[0] : EastAsia.Contains(country) ? "asian" : SubSaharanAfrica.Contains(country) ? "african" : Faces[0];

        return Roll(seed, face, Women.Contains(name));
    }

    /// <summary>A look for the player of a career from before the designer, who can change it later.</summary>
    public static CareerLook Random(Random random) => Roll((uint)random.Next(), Faces[random.Next(Faces.Length)], female: false);

    private static CareerLook Roll(uint seed, string face, bool female)
    {
        var hairs = female ? WomenHairs : MenHairs;

        return new CareerLook
        {
            Face = face,
            Female = female,
            Hair = hairs[seed / 7 % (uint)hairs.Length],
            HairColor = HairColors[seed / 53 % (face == Faces[0] ? 6u : 2u)],
            Stubble = !female && seed / 11 % 5 < 3
        };
    }

    /// <summary>What js/driver-3d.js needs to draw one driver.</summary>
    public static object Figure(CareerLook look, string name, string suit, string accent, string trim, int style, bool mirrored) => new
    {
        suit,
        accent,
        trim,
        style,
        mirrored,
        label = CareerFormat.Surname(name).ToUpperInvariant(),
        face = $"{(Faces.Contains(look.Face) ? look.Face : Faces[0])}-{(look.Female ? "female" : "male")}",
        hair = look.Hair,
        hairColor = look.HairColor,
        stubble = look is { Stubble: true, Female: false }
    };
}
