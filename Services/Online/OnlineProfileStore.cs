using System.Text.Json;
using MulticlassRace.Services.Browser;
using MulticlassRace.ViewModels;

namespace MulticlassRace.Services.Online;

/// <summary>
/// What the Online tab remembers between launches: the nickname, the player id that lets this dashboard
/// reclaim its place after a dropped connection, the last lobby address and the host's race settings.
/// It lives in the preferences file rather than the database: none of it belongs to a championship.
/// </summary>
public sealed class OnlineProfileStore(BrowserStorage storage)
{
    private const string NicknameKey = "online.nickname";
    private const string PlayerIdKey = "online.playerId";
    private const string LastAddressKey = "online.lastAddress";
    private const string HostSettingsKey = "online.hostSettings";
    private const string SkipHostChecksKey = "online.skipHostChecks";
    private const string HostClassesKey = "online.hostClassSetup";

    public async Task<string?> GetNicknameAsync()
    {
        var value = await storage.GetAsync(NicknameKey);
        return OnlineNickname.Validate(value) is null ? OnlineNickname.Normalize(value) : null;
    }

    public Task SetNicknameAsync(string nickname) => storage.SetAsync(NicknameKey, OnlineNickname.Normalize(nickname));

    /// <summary>Made once per install and kept, so a reconnect is recognised as the same driver.</summary>
    public async Task<string> GetPlayerIdAsync()
    {
        var value = await storage.GetAsync(PlayerIdKey);

        if (string.IsNullOrWhiteSpace(value) || value.Length > 64)
        {
            value = Guid.NewGuid().ToString("N");
            await storage.SetAsync(PlayerIdKey, value);
        }

        return value;
    }

    public Task<string?> GetLastAddressAsync() => storage.GetAsync(LastAddressKey);

    public Task SetLastAddressAsync(string address) => storage.SetAsync(LastAddressKey, address.Trim());

    public async Task<QuickRaceSettingsModel> GetHostSettingsAsync()
    {
        var json = await storage.GetAsync(HostSettingsKey);

        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                return JsonSerializer.Deserialize<QuickRaceSettingsModel>(json) ?? new QuickRaceSettingsModel();
            }
            catch (JsonException)
            {
                // A broken entry just means the host starts from the defaults.
            }
        }

        return new QuickRaceSettingsModel();
    }

    public Task SetHostSettingsAsync(QuickRaceSettingsModel settings) =>
        storage.SetAsync(HostSettingsKey, JsonSerializer.Serialize(settings));

    /// <summary>How the host last set up the classes; null when they never did.</summary>
    public async Task<LobbyClassSetup?> GetHostClassSetupAsync()
    {
        var json = await storage.GetAsync(HostClassesKey);

        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LobbyClassSetup>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public Task SetHostClassSetupAsync(LobbyClassSetup setup) =>
        storage.SetAsync(HostClassesKey, JsonSerializer.Serialize(setup));

    public async Task<bool> GetSkipHostChecksAsync() => await storage.GetAsync(SkipHostChecksKey) == "true";

    public Task SetSkipHostChecksAsync(bool skip) => storage.SetAsync(SkipHostChecksKey, skip ? "true" : "false");
}
