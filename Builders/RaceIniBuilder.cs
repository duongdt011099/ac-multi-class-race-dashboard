using System.Globalization;
using System.Text;
using MulticlassRace.Models;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Builders;

public sealed class RaceIniBuilder
{
    /// <summary>Driver name of the safety car in race.ini. Result imports ignore any entry with this name.</summary>
    public const string SafetyCarDriverName = "Safety Car";

    /// <summary>Lap limit written for a timed race so Assetto Corsa never ends it on its own.</summary>
    public const int TimedRaceLaps = 999;

    public string Build(
        Race race,
        SessionType sessionType,
        Driver? human,
        IReadOnlyList<Driver> drivers,
        string weather,
        double sunAngle,
        int playerStartPosition = 1,
        bool penalties = true,
        bool rollingStartLapCompensation = false,
        Func<string?, string?, string?>? resolveSkin = null,
        string? safetyCar = null,
        bool quickRace = false,
        Random? random = null,
        Func<Driver, (int Ballast, int Restrictor)>? handicap = null,
        DateOnly? date = null,
        (int Ambient, int Road)? temperature = null)
    {
        // A strength or aggression range works as in Content Manager: every launch rolls each car a value inside it.
        random ??= Random.Shared;
        var builder = new StringBuilder();

        void AppendAi(Driver? driver)
        {
            if (driver?.StrengthRange is { } strength)
            {
                builder.Append("AI_LEVEL=").AppendLine(strength.Pick(random).ToString(CultureInfo.InvariantCulture));
            }

            if (driver?.AggressionRange is { } aggression)
            {
                builder.Append("AI_AGGRESSION=").AppendLine(aggression.Pick(random).ToString(CultureInfo.InvariantCulture));
            }
        }

        void AppendHandicap(Driver? driver)
        {
            var (ballast, restrictor) = driver is null || handicap is null ? (0, 0) : handicap(driver);
            builder.Append("BALLAST=").AppendLine(ballast.ToString(CultureInfo.InvariantCulture));
            builder.Append("RESTRICTOR=").AppendLine(restrictor.ToString(CultureInfo.InvariantCulture));
        }

        string? ResolveSkin(string? car, string? skin)
        {
            var trimmed = skin?.Trim();
            return resolveSkin is null ? trimmed : resolveSkin(car?.Trim(), trimmed);
        }

        var opponents = drivers.Where(d => !d.IsHuman).ToList();
        var playerCar = human?.Car?.Trim();
        var playerSkin = ResolveSkin(playerCar, human?.Skin);

        // The safety car only leads the race formation lap; it is the last car of the grid and is not a competitor.
        var safetyCarId = sessionType == SessionType.Race && !string.IsNullOrWhiteSpace(safetyCar) ? safetyCar.Trim() : null;
        var safetyCarIndex = opponents.Count + 1;

        var model = "[BENCHMARK]\r\nACTIVE=0\r\n\r\n" +
            "[REPLAY]\r\nACTIVE=0\r\n\r\n" +
            "[REMOTE]\r\nACTIVE=0\r\nSERVER_IP=\r\nSERVER_PORT=\r\nNAME=\r\nTEAM=\r\nGUID=\r\nREQUESTED_CAR=\r\nPASSWORD=\r\n\r\n" +
            "[RESTART]\r\nACTIVE=0\r\n\r\n" +
            "[__PREVIEW_GENERATION]\r\nACTIVE=0\r\n\r\n";

        builder.Append(model);
        builder.Append("[LIGHTING]\r\n");
        builder.Append("SUN_ANGLE=").AppendLine(sunAngle.ToString("0.##", CultureInfo.InvariantCulture));
        builder.Append("CLOUD_SPEED=0.200\r\n");
        if (date is { } day)
        {
            // Read by CSP: sets the sun and the season of the track. Without it the computer's date is used.
            // Midnight as if in UTC, the way CSP itself writes down a day; the time comes from SUN_ANGLE.
            var midnight = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            builder.Append("__CM_DATE=").AppendLine(midnight.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        }
        builder.Append("\r\n");
        builder.Append("[RACE]\r\n");
        builder.Append("MODEL=").AppendLine(string.IsNullOrWhiteSpace(playerCar) ? "-" : playerCar);
        builder.Append("MODEL_CONFIG=\r\n");
        builder.Append("SKIN=").AppendLine(string.IsNullOrWhiteSpace(playerSkin) ? "-" : playerSkin);
        builder.Append("TRACK=").AppendLine(race.TrackName);
        builder.Append("CONFIG_TRACK=").AppendLine(race.TrackLayout ?? string.Empty);
        builder.Append("AI_LEVEL=100\r\n");
        builder.Append("CARS=").AppendLine((opponents.Count + 1 + (safetyCarId is null ? 0 : 1)).ToString());
        builder.Append("DRIFT_MODE=0\r\n");
        builder.Append("FIXED_SETUP=0\r\n");
        builder.Append("PENALTIES=").AppendLine(penalties ? "1" : "0");
        builder.Append("JUMP_START_PENALTY=0\r\n");
        // A timed race is 999 laps for Assetto Corsa (it has no timed races with a rolling start); the Lua
        // app runs the clock and ends the race on the leader's final lap.
        var timedRaceMinutes = sessionType == SessionType.Race
            ? RaceFormRules.NormalizeTimedRaceMinutes(race.TimedRaceMinutes)
            : null;
        var raceLaps = timedRaceMinutes is not null
            ? TimedRaceLaps
            : (race.NumberOfLaps ?? 0) + (sessionType == SessionType.Race && rollingStartLapCompensation ? 1 : 0);
        builder.Append("RACE_LAPS=").AppendLine(raceLaps.ToString());
        builder.Append("\r\n");

        builder.Append("[OPTIONS]\r\nUSE_MPH=0\r\n\r\n");
        builder.Append("[HEADER]\r\nVERSION=2\r\n__CM_FEATURE_SET=2\r\n");
        // Tells the Lua app the game was started from the dashboard; without it the app switches itself off.
        builder.Append("__MCR_DASHBOARD=1\r\n");
        // Unique per launch: the Lua app accepts each id once, so a stale race.ini cannot pass for a dashboard launch.
        builder.Append("__MCR_LAUNCH_ID=").AppendLine(Guid.NewGuid().ToString("N"));
        if (sessionType == SessionType.Race && rollingStartLapCompensation)
        {
            // The Lua app reads this custom header value to remove the formation segment from
            // exported race lap counts. Unknown HEADER values are ignored by Assetto Corsa.
            builder.Append("__MCR_ROLLING_START_LAP_OFFSET=1\r\n");
        }
        if (quickRace)
        {
            // The Lua app prefixes the result file name with "quick-race-" so the dashboard files it as a
            // quick race. Written per launch like the launch id, so a stale race.ini cannot carry it over.
            builder.Append("__MCR_QUICK_RACE=1\r\n");
        }
        if (safetyCarId is not null)
        {
            builder.Append("__MCR_SAFETY_CAR_INDEX=").AppendLine(safetyCarIndex.ToString(CultureInfo.InvariantCulture));
        }
        if (timedRaceMinutes is { } minutes)
        {
            builder.Append("__MCR_RACE_TIME_MINUTES=").AppendLine(minutes.ToString(CultureInfo.InvariantCulture));
        }
        builder.Append("\r\n");
        builder.Append("[LAP_INVALIDATOR]\r\nALLOWED_TYRES_OUT=-1\r\n\r\n");

        builder.Append("[CAR_0]\r\n");
        builder.Append("SETUP=\r\n");
        builder.Append("SKIN=").AppendLine(string.IsNullOrWhiteSpace(playerSkin) ? "-" : playerSkin);
        builder.Append("MODEL=-\r\n");
        builder.Append("MODEL_CONFIG=\r\n");
        AppendHandicap(human);
        builder.Append("DRIVER_NAME=").AppendLine(human?.DriverName ?? string.Empty);
        builder.Append("NATIONALITY=").AppendLine(human?.Nationality ?? string.Empty);
        builder.Append("NATION_CODE=").AppendLine(Countries.GetNationCode(human?.Nationality));
        AppendAi(human);
        builder.Append("\r\n");

        for (var i = 0; i < opponents.Count; i++)
        {
            var driver = opponents[i];
            builder.Append($"[CAR_{i + 1}]\r\n");
            builder.Append("MODEL=").AppendLine(driver.Car?.Trim());
            builder.Append("SKIN=").AppendLine(ResolveSkin(driver.Car, driver.Skin));
            AppendHandicap(driver);
            builder.Append("DRIVER_NAME=").AppendLine(driver.DriverName?.Trim());
            builder.Append("NATIONALITY=").AppendLine(driver.Nationality?.Trim() ?? string.Empty);
            builder.Append("NATION_CODE=").AppendLine(Countries.GetNationCode(driver.Nationality));
            AppendAi(driver);
            builder.Append("\r\n");
        }

        if (safetyCarId is not null)
        {
            builder.Append($"[CAR_{safetyCarIndex}]\r\n");
            builder.Append("MODEL=").AppendLine(safetyCarId);
            builder.Append("SKIN=").AppendLine(ResolveSkin(safetyCarId, null));
            builder.Append("BALLAST=0\r\nRESTRICTOR=0\r\n");
            builder.Append("DRIVER_NAME=Safety Car\r\nNATIONALITY=\r\nNATION_CODE=\r\n\r\n");
        }

        builder.Append("[GHOST_CAR]\r\nRECORDING=0\r\nPLAYING=0\r\nLOAD=0\r\nFILE=\r\nENABLED=0\r\nSECONDS_ADVANTAGE=0\r\n\r\n");
        builder.Append("[GROOVE]\r\nVIRTUAL_LAPS=10\r\nMAX_LAPS=30\r\nSTARTING_LAPS=0\r\n\r\n");
        var (ambient, road) = temperature ?? (18, 14);
        builder.Append("[TEMPERATURE]\r\nAMBIENT=").AppendLine(ambient.ToString(CultureInfo.InvariantCulture));
        builder.Append("ROAD=").AppendLine(road.ToString(CultureInfo.InvariantCulture));
        builder.Append("\r\n");
        builder.Append("[WEATHER]\r\nNAME=").AppendLine(string.IsNullOrWhiteSpace(weather) ? "3_clear" : weather.Trim());
        builder.Append("\r\n");
        builder.Append("[WIND]\r\nSPEED_KMH_MIN=5.5\r\nSPEED_KMH_MAX=5.5\r\nDIRECTION_DEG=340\r\n\r\n");
        builder.Append("[DYNAMIC_TRACK]\r\nSESSION_START=200\r\nRANDOMNESS=200\r\nLAP_GAIN=132\r\nSESSION_TRANSFER=200\r\n\r\n");

        var (sessionName, sessionTypeValue, durationMinutes) = sessionType switch
        {
            SessionType.Practice => ("Practice", 1, Math.Clamp(race.PracticeSessionMinutes ?? 20, 0, 90)),
            SessionType.Qualifying => ("Qualifying", 2, Math.Clamp(race.QualifyingSessionMinutes ?? 20, 5, 90)),
            _ => ("Race", 3, 0)
        };

        builder.Append("[SESSION_0]\r\n");
        builder.Append("NAME=").AppendLine(sessionName);
        builder.Append("TYPE=").AppendLine(sessionTypeValue.ToString());

        if (sessionType == SessionType.Race)
        {
            builder.Append("LAPS=").AppendLine(raceLaps.ToString());
            builder.Append("DURATION_MINUTES=0\r\n");
            builder.Append("STARTING_POSITION=").AppendLine(playerStartPosition.ToString());
            builder.Append("SPAWN_SET=START\r\n");
        }
        else
        {
            builder.Append("DURATION_MINUTES=").AppendLine(durationMinutes.ToString());
            builder.Append("SPAWN_SET=PIT\r\n");
        }

        // AppendLine ends lines the way the dashboard's own system does; the game is a Windows program on every one.
        return builder.Replace("\r\n", "\n").Replace("\n", "\r\n").ToString();
    }

}
