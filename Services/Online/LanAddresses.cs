using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MulticlassRace.Services.Online;

/// <param name="Address">IPv4 address other drivers type in to join.</param>
/// <param name="AdapterName">The Windows adapter it belongs to, so a driver can tell Wi-Fi from a VPN.</param>
/// <param name="HasGateway">Adapters with a gateway are the ones on a real network; listed first.</param>
public sealed record LanAddress(string Address, string AdapterName, bool HasGateway);

public interface ILanAddressProvider
{
    IReadOnlyList<LanAddress> GetAddresses();
}

/// <summary>
/// The addresses this PC can be reached on. Virtual LANs (Radmin VPN, ZeroTier, Tailscale, Hamachi) are
/// kept on purpose: they are how "LAN" races are usually run over the internet, and they often have no
/// gateway, so they are listed after the adapters that do rather than dropped.
/// </summary>
public sealed class LanAddressProvider : ILanAddressProvider
{
    public IReadOnlyList<LanAddress> GetAddresses()
    {
        var found = new List<LanAddress>();

        NetworkInterface[] adapters;

        try
        {
            adapters = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return found;
        }

        foreach (var adapter in adapters)
        {
            if (adapter.OperationalStatus != OperationalStatus.Up
                || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            IPInterfaceProperties properties;

            try
            {
                properties = adapter.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var hasGateway = properties.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));

            foreach (var unicast in properties.UnicastAddresses)
            {
                var address = unicast.Address;

                if (address.AddressFamily == AddressFamily.InterNetwork && IsUsable(address))
                {
                    found.Add(new LanAddress(address.ToString(), adapter.Name, hasGateway));
                }
            }
        }

        return found
            .DistinctBy(a => a.Address)
            .OrderByDescending(a => a.HasGateway)
            .ToList();
    }

    /// <summary>Not loopback and not a self-assigned 169.254.x.x address (an adapter that found no network).</summary>
    internal static bool IsUsable(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        return !(bytes[0] == 169 && bytes[1] == 254);
    }
}

/// <summary>What a driver types to join: an address or host name, optionally with :port.</summary>
public static class LobbyAddress
{
    public static bool TryParse(string? input, out string host, out int port, out string? error)
    {
        host = string.Empty;
        port = LobbyProtocol.DefaultPort;
        error = null;

        var value = (input ?? string.Empty).Trim();

        if (value.Length == 0)
        {
            error = "Type the host's address, for example 192.168.1.20.";
            return false;
        }

        if (!Uri.TryCreate($"http://{value}", UriKind.Absolute, out var uri)
            || uri.PathAndQuery != "/" || !string.IsNullOrEmpty(uri.UserInfo) || uri.Host.Length == 0)
        {
            error = "That is not an address. Type it like 192.168.1.20 or 192.168.1.20:9650.";
            return false;
        }

        host = uri.Host;
        port = uri.IsDefaultPort && !value.EndsWith(":80", StringComparison.Ordinal) ? LobbyProtocol.DefaultPort : uri.Port;
        return true;
    }
}
