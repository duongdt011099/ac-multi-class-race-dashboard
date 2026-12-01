using System.Globalization;
using System.Text;
using MulticlassRace.Services.Online;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Builders;

/// <summary>A car on the race server's grid, with the skin already settled (the server needs one).</summary>
public sealed record AcServerEntry(string Name, string Car, string Skin, string? Team, string? SteamId);

/// <summary>Everything the host's race server needs to know about one race from the lobby.</summary>
public sealed record AcServerRace(
    string ServerName,
    LobbyRaceSettings Settings,
    IReadOnlyList<AcServerEntry> Entries,
    string Password,
    string AdminPassword,
    int TcpPort = AcServerConfigBuilder.DefaultTcpPort,
    int UdpPort = AcServerConfigBuilder.DefaultUdpPort,
    int HttpPort = AcServerConfigBuilder.DefaultHttpPort);

/// <summary>
/// Writes server_cfg.ini and entry_list.ini for Assetto Corsa's own race server (acServer.exe in the game's "server"
/// folder), the way its server manager does. The race is LAN only: it is never listed on the public lobby.
/// </summary>
public static class AcServerConfigBuilder
{
    // The ports the host network check opens.
    public const int DefaultTcpPort = 9600;
    public const int DefaultUdpPort = 9600;
    public const int DefaultHttpPort = 8081;

    /// <summary>How long the server waits on the grid before the race starts, so everyone has loaded in.</summary>
    public const int RaceWaitSeconds = 90;

    public static string BuildServerConfig(AcServerRace race)
    {
        var settings = race.Settings;
        var builder = new StringBuilder();

        void Line(string key, object? value) =>
            builder.Append(key).Append('=').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append("\r\n");

        builder.Append("[SERVER]\r\n");
        Line("NAME", OneLine(race.ServerName));
        Line("CARS", string.Join(';', race.Entries.Select(e => e.Car).Distinct(StringComparer.OrdinalIgnoreCase)));
        Line("CONFIG_TRACK", settings.LayoutId ?? string.Empty);
        Line("TRACK", settings.TrackId);
        Line("SUN_ANGLE", Math.Round(settings.SunAngle, 2));
        Line("PASSWORD", race.Password);
        Line("ADMIN_PASSWORD", race.AdminPassword);
        Line("UDP_PORT", race.UdpPort);
        Line("TCP_PORT", race.TcpPort);
        Line("HTTP_PORT", race.HttpPort);
        Line("MAX_BALLAST_KG", 0);
        Line("QUALIFY_MAX_WAIT_PERC", 120);
        Line("RACE_PIT_WINDOW_START", 0);
        Line("RACE_PIT_WINDOW_END", 0);
        Line("REVERSED_GRID_RACE_POSITIONS", 0);
        Line("LOCKED_ENTRY_LIST", 0);
        Line("PICKUP_MODE_ENABLED", 1);
        Line("LOOP_MODE", 0);
        Line("SLEEP_TIME", 1);
        Line("CLIENT_SEND_INTERVAL_HZ", 18);
        Line("SEND_BUFFER_SIZE", 0);
        Line("RECV_BUFFER_SIZE", 0);
        Line("RACE_OVER_TIME", 120);
        Line("KICK_QUORUM", 85);
        Line("VOTING_QUORUM", 80);
        Line("VOTE_DURATION", 20);
        Line("BLACKLIST_MODE", 0);
        Line("FUEL_RATE", 100);
        Line("DAMAGE_MULTIPLIER", 100);
        Line("TYRE_WEAR_RATE", 100);
        Line("ALLOWED_TYRES_OUT", settings.Penalties ? 2 : -1);
        Line("ABS_ALLOWED", 1);
        Line("TC_ALLOWED", 1);
        Line("STABILITY_ALLOWED", 1);
        Line("AUTOCLUTCH_ALLOWED", 1);
        Line("TYRE_BLANKETS_ALLOWED", 1);
        Line("FORCE_VIRTUAL_MIRROR", 0);
        // LAN only: the race never shows on Kunos' public server list.
        Line("REGISTER_TO_LOBBY", 0);
        Line("MAX_CLIENTS", Math.Max(1, race.Entries.Count));
        Line("NUM_THREADS", 2);
        Line("UDP_PLUGIN_LOCAL_PORT", 0);
        Line("UDP_PLUGIN_ADDRESS", string.Empty);
        Line("AUTH_PLUGIN_ADDRESS", string.Empty);
        Line("LEGAL_TYRES", string.Empty);
        Line("START_RULE", settings.Penalties ? 1 : 0);
        Line("RACE_GAS_PENALTY_DISABLED", settings.Penalties ? 0 : 1);
        Line("RESULT_SCREEN_TIME", 60);
        Line("RACE_EXTRA_LAP", 0);
        builder.Append("\r\n");

        if (settings.QualifyingEnabled)
        {
            builder.Append("[QUALIFY]\r\n");
            Line("NAME", "Qualify");
            Line("TIME", RaceFormRules.ClampQualifyingMinutes(settings.QualifyingMinutes));
            Line("IS_OPEN", 1);
            builder.Append("\r\n");
        }

        builder.Append("[RACE]\r\n");
        Line("NAME", "Race");

        // A timed race is native here: the server runs the clock and ends the race on the leader's next lap.
        if (settings.TimedRaceMinutes is > 0 and var minutes)
        {
            Line("LAPS", 0);
            Line("TIME", minutes);
        }
        else
        {
            Line("LAPS", Math.Max(1, settings.NumberOfLaps ?? 1));
        }

        Line("WAIT_TIME", RaceWaitSeconds);
        Line("IS_OPEN", 1);
        builder.Append("\r\n");

        builder.Append("[DYNAMIC_TRACK]\r\n");
        Line("SESSION_START", 95);
        Line("RANDOMNESS", 2);
        Line("SESSION_TRANSFER", 90);
        Line("LAP_GAIN", 10);
        builder.Append("\r\n");

        builder.Append("[WEATHER_0]\r\n");
        Line("GRAPHICS", string.IsNullOrWhiteSpace(settings.Weather) ? "3_clear" : settings.Weather.Trim());
        Line("BASE_TEMPERATURE_AMBIENT", 18);
        Line("BASE_TEMPERATURE_ROAD", 6);
        Line("VARIATION_AMBIENT", 1);
        Line("VARIATION_ROAD", 1);
        Line("WIND_BASE_SPEED_MIN", 0);
        Line("WIND_BASE_SPEED_MAX", 0);
        Line("WIND_BASE_DIRECTION", 0);
        Line("WIND_VARIATION_DIRECTION", 0);

        return builder.ToString();
    }

    /// <summary>
    /// One car per driver, in grid order (the server lines the race up in entry list order when nobody qualifies).
    /// A Steam ID seats that driver in their own car; without one the server gives them the first free car of the
    /// model they ask for.
    /// </summary>
    public static string BuildEntryList(IReadOnlyList<AcServerEntry> entries)
    {
        var builder = new StringBuilder();

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            builder.Append($"[CAR_{i}]\r\n");
            builder.Append("MODEL=").Append(entry.Car).Append("\r\n");
            builder.Append("SKIN=").Append(entry.Skin).Append("\r\n");
            builder.Append("SPECTATOR_MODE=0\r\n");
            builder.Append("DRIVERNAME=").Append(OneLine(entry.Name)).Append("\r\n");
            builder.Append("TEAM=").Append(OneLine(entry.Team ?? string.Empty)).Append("\r\n");
            builder.Append("GUID=").Append(entry.SteamId ?? string.Empty).Append("\r\n");
            builder.Append("BALLAST=0\r\n");
            builder.Append("RESTRICTOR=0\r\n\r\n");
        }

        return builder.ToString();
    }

    /// <summary>A value that cannot break out of its INI line.</summary>
    private static string OneLine(string value) => new(value.Where(c => !char.IsControl(c) && c is not '[' and not ']').ToArray());
}
