using System.Text;

namespace MulticlassRace.Builders;

/// <summary>Where and as whom this PC joins the host's race server.</summary>
public sealed record OnlineRaceJoin(
    string ServerIp,
    int TcpPort,
    int HttpPort,
    string Password,
    string DriverName,
    string Car,
    string? Skin,
    string TrackId,
    string? LayoutId,
    string? SteamId);

/// <summary>
/// race.ini for joining an online race, as Content Manager writes it: the [REMOTE] section makes Assetto Corsa connect
/// to the server instead of starting an offline session. Track, weather and sessions come from the server.
/// </summary>
public static class OnlineRaceIniBuilder
{
    public static string Build(OnlineRaceJoin join)
    {
        var name = OneLine(join.DriverName);
        var skin = string.IsNullOrWhiteSpace(join.Skin) ? string.Empty : join.Skin.Trim();
        var builder = new StringBuilder();

        builder.Append("[BENCHMARK]\r\nACTIVE=0\r\n\r\n");
        builder.Append("[REPLAY]\r\nACTIVE=0\r\n\r\n");
        builder.Append("[RESTART]\r\nACTIVE=0\r\n\r\n");
        builder.Append("[__PREVIEW_GENERATION]\r\nACTIVE=0\r\n\r\n");

        builder.Append("[REMOTE]\r\n");
        builder.Append("ACTIVE=1\r\n");
        builder.Append("SERVER_IP=").Append(join.ServerIp).Append("\r\n");
        builder.Append("SERVER_PORT=").Append(join.TcpPort).Append("\r\n");
        builder.Append("SERVER_HTTP_PORT=").Append(join.HttpPort).Append("\r\n");
        builder.Append("NAME=").Append(name).Append("\r\n");
        builder.Append("TEAM=\r\n");
        builder.Append("GUID=").Append(join.SteamId ?? string.Empty).Append("\r\n");
        builder.Append("REQUESTED_CAR=").Append(join.Car).Append("\r\n");
        builder.Append("PASSWORD=").Append(join.Password).Append("\r\n\r\n");

        builder.Append("[RACE]\r\n");
        builder.Append("MODEL=").Append(join.Car).Append("\r\n");
        builder.Append("MODEL_CONFIG=\r\n");
        builder.Append("SKIN=").Append(skin).Append("\r\n");
        builder.Append("TRACK=").Append(join.TrackId).Append("\r\n");
        builder.Append("CONFIG_TRACK=").Append(join.LayoutId ?? string.Empty).Append("\r\n");
        builder.Append("AI_LEVEL=100\r\n");
        builder.Append("CARS=1\r\n");
        builder.Append("DRIFT_MODE=0\r\n");
        builder.Append("FIXED_SETUP=0\r\n");
        builder.Append("PENALTIES=1\r\n");
        builder.Append("JUMP_START_PENALTY=0\r\n\r\n");

        builder.Append("[OPTIONS]\r\nUSE_MPH=0\r\n\r\n");
        builder.Append("[HEADER]\r\nVERSION=2\r\n");
        // Marks the launch as the dashboard's, like an offline session; the Lua app reads these.
        builder.Append("__MCR_DASHBOARD=1\r\n");
        builder.Append("__MCR_LAUNCH_ID=").Append(Guid.NewGuid().ToString("N")).Append("\r\n");
        builder.Append("__MCR_ONLINE=1\r\n\r\n");

        builder.Append("[CAR_0]\r\n");
        builder.Append("SETUP=\r\n");
        builder.Append("SKIN=").Append(skin).Append("\r\n");
        builder.Append("MODEL=-\r\n");
        builder.Append("MODEL_CONFIG=\r\n");
        builder.Append("BALLAST=0\r\n");
        builder.Append("RESTRICTOR=0\r\n");
        builder.Append("DRIVER_NAME=").Append(name).Append("\r\n");
        builder.Append("NATIONALITY=\r\n");
        builder.Append("NATION_CODE=\r\n\r\n");

        builder.Append("[GHOST_CAR]\r\nRECORDING=0\r\nPLAYING=0\r\nLOAD=0\r\nFILE=\r\nENABLED=0\r\nSECONDS_ADVANTAGE=0\r\n\r\n");

        // Assetto Corsa wants a session to read even when the server decides them.
        builder.Append("[SESSION_0]\r\nNAME=Nothing\r\nTYPE=1\r\nDURATION_MINUTES=0\r\nSPAWN_SET=PIT\r\n");

        return builder.ToString();
    }

    private static string OneLine(string value) => new(value.Where(c => !char.IsControl(c)).ToArray());
}
