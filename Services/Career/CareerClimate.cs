namespace MulticlassRace.Services.Career;

/// <summary>The usual weather of the real circuits through the year. Estimates, close enough to tell January from July.</summary>
public static class CareerClimate
{
    /// <summary>Usual afternoon temperature in °C and share of clouds (0-1), at the end of January and of July.</summary>
    private sealed record Climate(double January, double July, double JanuaryClouds, double JulyClouds);

    private static readonly Climate Temperate = new(8, 25, 0.65, 0.4);

    private static readonly Dictionary<string, Climate> Climates = new()
    {
        ["Lusail International Circuit"] = new(22, 42, 0.25, 0.05),
        ["Imola"] = new(6, 31, 0.6, 0.2),
        ["Silverstone"] = new(7, 22, 0.75, 0.6),
        ["Spa-Francorchamps"] = new(3, 21, 0.8, 0.6),
        ["Circuit de la Sarthe"] = new(8, 26, 0.7, 0.4),
        ["Interlagos"] = new(28, 22, 0.65, 0.35),
        ["Circuit of the Americas"] = new(16, 36, 0.45, 0.2),
        ["Fuji Speedway"] = new(7, 28, 0.25, 0.7),
        ["Bahrain International Circuit"] = new(20, 39, 0.3, 0.05),
        ["Daytona International Speedway"] = new(20, 32, 0.35, 0.5),
        ["Sebring International Raceway"] = new(23, 33, 0.3, 0.5),
        ["Long Beach Street Circuit"] = new(20, 27, 0.35, 0.2),
        ["Laguna Seca"] = new(16, 21, 0.45, 0.3),
        ["Detroit Street Circuit"] = new(0, 28, 0.75, 0.35),
        ["Watkins Glen International"] = new(-1, 27, 0.75, 0.4),
        ["Canadian Tire Motorsport Park (Mosport)"] = new(-2, 26, 0.7, 0.35),
        ["Road America"] = new(-3, 27, 0.65, 0.35),
        ["Virginia International Raceway"] = new(9, 31, 0.45, 0.4),
        ["Indianapolis Motor Speedway"] = new(2, 29, 0.65, 0.35),
        ["Road Atlanta"] = new(11, 32, 0.5, 0.4),
        ["Barcelona-Catalunya"] = new(14, 29, 0.35, 0.15),
        ["Paul Ricard"] = new(12, 29, 0.35, 0.1),
        ["Algarve International Circuit"] = new(16, 29, 0.4, 0.05),
        ["Jerez"] = new(16, 34, 0.4, 0.05)
    };

    /// <summary>From a clear sky to a closed one, with how much each cools the air and warms the asphalt.</summary>
    private static readonly (string Weather, double Air, double Road)[] Skies =
    [
        ("3_clear", 0, 14),
        ("4_mid_clear", 0, 11),
        ("5_light_clouds", -1, 8),
        ("6_mid_clouds", -2, 5),
        ("7_heavy_clouds", -4, 2)
    ];

    /// <summary>A sky for a day at a circuit: the cloudier the season there, the more likely a grey one.</summary>
    public static string PickWeather(string circuit, DateOnly date, Random random)
    {
        var climate = Climates.GetValueOrDefault(circuit, Temperate);
        var clouds = Between(climate.JanuaryClouds, climate.JulyClouds, date);
        var pick = random.NextDouble();

        // Binomial: 0 to 4 of four "is there more cloud" steps come out as yes.
        double[] ways = [1, 4, 6, 4, 1];

        for (var i = 0; i < Skies.Length - 1; i++)
        {
            pick -= ways[i] * Math.Pow(clouds, i) * Math.Pow(1 - clouds, Skies.Length - 1 - i);

            if (pick < 0)
            {
                return Skies[i].Weather;
            }
        }

        return Skies[^1].Weather;
    }

    /// <summary>Air and asphalt temperature in °C for a session, within what Assetto Corsa's cars and tyres are made for.</summary>
    public static (int Ambient, int Road) Temperature(string circuit, DateOnly date, string weather, double sunAngle)
    {
        var climate = Climates.GetValueOrDefault(circuit, Temperate);
        var sky = Skies.FirstOrDefault(s => s.Weather == weather, Skies[2]);

        // See SessionConditionOptions.TimeOfDay: 16 degrees an hour, 13:00 is zero. The day is warmest around 15:00.
        var hour = 13 + sunAngle / 16;
        var ambient = Between(climate.January, climate.July, date) + sky.Air - 0.9 * Math.Abs(hour - 15);
        var sun = Math.Max(0, 1 - Math.Abs(hour - 14) / 7);
        var air = (int)Math.Round(Math.Clamp(ambient, 5, 38));

        return (air, air + (int)Math.Round(sky.Road * sun));
    }

    /// <summary>A value on its way between the end of January and the end of July, the extremes of the year.</summary>
    private static double Between(double january, double july, DateOnly date)
    {
        var share = (1 - Math.Cos(2 * Math.PI * (date.DayOfYear - 28) / 365.25)) / 2;
        return january + (july - january) * share;
    }
}
