using Microsoft.Win32;

namespace MulticlassRace.Services.Online;

/// <summary>Who is signed in to Steam on this PC: the race server seats each driver in their own car by it.</summary>
public interface ISteamIdentity
{
    /// <summary>The signed-in user's SteamID64, or null when Steam is not running or nobody is signed in.</summary>
    string? GetSteamId();
}

/// <summary>
/// Reads the account Steam has active from the registry (Steam keeps it there while it runs). The SteamID64 of an
/// individual account is a fixed base plus that account number.
/// </summary>
public sealed class SteamIdentity : ISteamIdentity
{
    private const ulong IndividualAccountBase = 76561197960265728UL;

    public string? GetSteamId()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            var accountId = Convert.ToUInt64(key?.GetValue("ActiveUser") ?? 0);
            return FromAccountId(accountId);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException
                                       or FormatException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    public static string? FromAccountId(ulong accountId) =>
        accountId is 0 or > uint.MaxValue ? null : (IndividualAccountBase + accountId).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
