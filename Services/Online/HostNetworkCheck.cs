using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace MulticlassRace.Services.Online;

public enum NetworkCheckStatus
{
    Pass,

    /// <summary>Not needed yet, or may cause trouble; does not stop a lobby from working.</summary>
    Warning,
    Fail,

    /// <summary>The check itself could not run.</summary>
    Unknown
}

public sealed record NetworkCheckItem(string Title, NetworkCheckStatus Status, string Detail);

public sealed record NetworkCheckReport(IReadOnlyList<NetworkCheckItem> Items)
{
    /// <summary>Nothing stands in the way of drivers reaching the lobby, as far as this PC can tell.</summary>
    public bool AllPassed => Items.All(i => i.Status is NetworkCheckStatus.Pass or NetworkCheckStatus.Warning);
}

public enum FirewallFixOutcome
{
    Added,

    /// <summary>The user said no to the Windows administrator prompt.</summary>
    Cancelled,
    Failed
}

public interface IHostNetworkCheck
{
    Task<NetworkCheckReport> RunAsync();

    /// <summary>Adds the inbound rules the lobby (and later the race server) needs; asks Windows for administrator rights.</summary>
    Task<FirewallFixOutcome> AddFirewallRulesAsync();
}

/// <summary>
/// Checks what a host's PC needs before other drivers can reach the lobby: an inbound firewall rule for the
/// lobby port, a network that Windows treats as Private, and an address to give out. It cannot prove that
/// another PC gets through (only a driver joining proves that), but it catches the usual causes.
/// The rules are limited to Private and Domain networks, on purpose: a lobby has no business being open on
/// a café's Wi-Fi.
/// </summary>
public sealed class HostNetworkCheck(ILanAddressProvider addresses, ILogger<HostNetworkCheck> logger) : IHostNetworkCheck
{
    public const string RulePrefix = "Endurance Race Dashboard - ";

    /// <summary>
    /// The race server rules are for the next phase (the race itself on acServer). They are added with the
    /// lobby rule so the host only has to say yes once.
    /// </summary>
    public static readonly IReadOnlyList<FirewallRule> Rules = new[]
    {
        new FirewallRule(RulePrefix + $"Online Lobby (TCP {LobbyProtocol.DefaultPort})", "TCP", LobbyProtocol.DefaultPort, IsLobby: true),
        new FirewallRule(RulePrefix + "Race Server (TCP 9600)", "TCP", 9600, IsLobby: false),
        new FirewallRule(RulePrefix + "Race Server (UDP 9600)", "UDP", 9600, IsLobby: false),
        new FirewallRule(RulePrefix + "Race Server HTTP (TCP 8081)", "TCP", 8081, IsLobby: false)
    };

    public async Task<NetworkCheckReport> RunAsync()
    {
        var items = new List<NetworkCheckItem>();
        var lan = addresses.GetAddresses();

        items.Add(lan.Count > 0
            ? new NetworkCheckItem("Network address", NetworkCheckStatus.Pass,
                $"Drivers join at {string.Join(", ", lan.Select(a => a.Address))}.")
            : new NetworkCheckItem("Network address", NetworkCheckStatus.Fail,
                "This PC is not connected to a network, so nobody can join."));

        var probe = await ProbeAsync();

        if (probe is null)
        {
            items.Add(new NetworkCheckItem("Windows Firewall", NetworkCheckStatus.Unknown,
                "The firewall could not be checked. Adding the rules below still works."));
            return new NetworkCheckReport(items);
        }

        items.AddRange(Evaluate(probe));
        return new NetworkCheckReport(items);
    }

    /// <summary>Turns what Windows reported into the checklist; separate from the probe so it can be tested.</summary>
    internal static IEnumerable<NetworkCheckItem> Evaluate(FirewallProbe probe)
    {
        bool FirewallOn(string profile) =>
            probe.Firewall.FirstOrDefault(f => string.Equals(f.Name, profile, StringComparison.OrdinalIgnoreCase))?.Enabled
                is not { } enabled || !string.Equals(enabled, "False", StringComparison.OrdinalIgnoreCase);

        // NetworkCategory says DomainAuthenticated where the firewall profile is just called Domain.
        var categories = probe.Profiles
            .Select(p => p.Category.StartsWith("Domain", StringComparison.OrdinalIgnoreCase) ? "Domain" : p.Category)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var guarded = categories.Count == 0 ? new List<string> { "Private" } : categories.Where(FirewallOn).ToList();

        bool HasRule(FirewallRule rule) => probe.Rules.Contains(rule.Name, StringComparer.OrdinalIgnoreCase);

        var lobby = Rules.First(r => r.IsLobby);

        if (guarded.Count == 0)
        {
            yield return new NetworkCheckItem($"Lobby port (TCP {lobby.Port})", NetworkCheckStatus.Pass,
                "Windows Firewall is off for this network.");
        }
        else if (HasRule(lobby))
        {
            yield return new NetworkCheckItem($"Lobby port (TCP {lobby.Port})", NetworkCheckStatus.Pass,
                "Windows Firewall lets drivers in.");
        }
        else
        {
            yield return new NetworkCheckItem($"Lobby port (TCP {lobby.Port})", NetworkCheckStatus.Fail,
                "Windows Firewall will block drivers. Click Add firewall rules.");
        }

        var raceRulesMissing = Rules.Where(r => !r.IsLobby && !HasRule(r)).ToList();

        yield return guarded.Count == 0 || raceRulesMissing.Count == 0
            ? new NetworkCheckItem("Race server ports (TCP/UDP 9600, TCP 8081)", NetworkCheckStatus.Pass, "Ready for when races run online.")
            : new NetworkCheckItem("Race server ports (TCP/UDP 9600, TCP 8081)", NetworkCheckStatus.Warning,
                "Not needed yet: the race itself goes online in a later version. Add firewall rules covers them too.");

        var publicNetworks = probe.Profiles
            .Where(p => string.Equals(p.Category, "Public", StringComparison.OrdinalIgnoreCase))
            .Select(p => string.IsNullOrWhiteSpace(p.Name) ? p.Alias : p.Name)
            .ToList();

        if (publicNetworks.Count > 0 && FirewallOn("Public"))
        {
            yield return new NetworkCheckItem("Network type", NetworkCheckStatus.Fail,
                $"Windows treats {string.Join(", ", publicNetworks)} as a Public network and blocks drivers there. " +
                "Open Windows Settings > Network & internet, pick the network and set it to Private.");
        }
        else
        {
            yield return new NetworkCheckItem("Network type", NetworkCheckStatus.Pass,
                categories.Count == 0 ? "No network profile reported." : "The network is set to Private.");
        }
    }

    private async Task<FirewallProbe?> ProbeAsync()
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            $p = @(Get-NetConnectionProfile | ForEach-Object { @{ Name = [string]$_.Name; Alias = [string]$_.InterfaceAlias; Category = [string]$_.NetworkCategory } })
            $f = @(Get-NetFirewallProfile | ForEach-Object { @{ Name = [string]$_.Name; Enabled = [string]$_.Enabled } })
            $r = @(Get-NetFirewallRule -DisplayName 'Endurance Race Dashboard - *' | Where-Object { [string]$_.Enabled -eq 'True' -and [string]$_.Direction -eq 'Inbound' -and [string]$_.Action -eq 'Allow' } | ForEach-Object { [string]$_.DisplayName })
            ConvertTo-Json -Compress -Depth 4 -InputObject @{ Profiles = $p; Firewall = $f; Rules = $r }
            """;

        try
        {
            var output = await RunPowerShellAsync(script);

            if (output is null)
            {
                return null;
            }

            return JsonSerializer.Deserialize<FirewallProbe>(output, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is JsonException or Win32Exception or InvalidOperationException or IOException)
        {
            logger.LogWarning(ex, "The firewall check failed");
            return null;
        }
    }

    public async Task<FirewallFixOutcome> AddFirewallRulesAsync()
    {
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine($"Get-NetFirewallRule -DisplayName '{RulePrefix}*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule");

        foreach (var rule in Rules)
        {
            script.AppendLine(
                $"New-NetFirewallRule -DisplayName '{rule.Name}' -Direction Inbound -Action Allow -Protocol {rule.Protocol} " +
                $"-LocalPort {rule.Port} -Profile Private,Domain | Out-Null");
        }

        try
        {
            var exitCode = await RunElevatedAsync(script.ToString());
            return exitCode == 0 ? FirewallFixOutcome.Added : FirewallFixOutcome.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED: the user said no to the administrator prompt.
            return FirewallFixOutcome.Cancelled;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(ex, "Adding the firewall rules failed");
            return FirewallFixOutcome.Failed;
        }
    }

    private static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

    private static async Task<string?> RunPowerShellAsync(string script)
    {
        var info = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {Encode(script)}")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(info);

        if (process is null)
        {
            return null;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output) ? output.Trim() : null;
    }

    /// <summary>Runs the script as administrator; Windows shows its prompt. Returns the exit code.</summary>
    private static async Task<int> RunElevatedAsync(string script)
    {
        var info = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {Encode(script)}")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        using var process = Process.Start(info) ?? throw new InvalidOperationException("PowerShell did not start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(timeout.Token);
        return process.ExitCode;
    }
}

public sealed record FirewallRule(string Name, string Protocol, int Port, bool IsLobby);

/// <summary>What the PowerShell probe reports; property names match its JSON.</summary>
public sealed class FirewallProbe
{
    public List<ConnectionProfile> Profiles { get; set; } = new();

    public List<FirewallProfile> Firewall { get; set; } = new();

    public List<string> Rules { get; set; } = new();

    public sealed class ConnectionProfile
    {
        public string Name { get; set; } = string.Empty;

        public string Alias { get; set; } = string.Empty;

        public string Category { get; set; } = string.Empty;
    }

    public sealed class FirewallProfile
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>"True", "False" or "NotConfigured" (which means on).</summary>
        public string Enabled { get; set; } = string.Empty;
    }
}
