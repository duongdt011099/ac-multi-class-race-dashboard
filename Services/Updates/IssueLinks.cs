using System.Runtime.InteropServices;
using MulticlassRace.Configuration;

namespace MulticlassRace.Services.Updates;

/// <summary>
/// Links to the project's GitHub issues, for the "Report a problem" menu. A new bug report comes with the
/// app version, Windows version and language already filled in, so the reporter only describes the problem.
/// Uses the same repository as the update check.
/// </summary>
public static class IssueLinks
{
    private const string GitHub = "https://github.com";

    public static string? Issues(UpdateCheckOptions options) =>
        options.IsConfigured ? $"{RepositoryUrl(options)}/issues" : null;

    public static string? NewBugReport(UpdateCheckOptions options, string appVersion, string language)
    {
        if (!options.IsConfigured)
        {
            return null;
        }

        var body =
            "### What happened?\n\n\n" +
            "### Steps to reproduce\n1. \n2. \n3. \n\n" +
            "### What did you expect to happen?\n\n\n" +
            "### Environment\n" +
            $"- App version: {appVersion}\n" +
            $"- Windows: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})\n" +
            $"- Language: {language}\n";

        return NewIssue(options, "bug", "[Bug] ", body);
    }

    public static string? NewFeatureRequest(UpdateCheckOptions options, string appVersion)
    {
        if (!options.IsConfigured)
        {
            return null;
        }

        var body =
            "### What would you like to see?\n\n\n" +
            "### Why would it help?\n\n\n" +
            $"_App version: {appVersion}_\n";

        return NewIssue(options, "enhancement", "[Feature] ", body);
    }

    private static string RepositoryUrl(UpdateCheckOptions options) =>
        $"{GitHub}/{Uri.EscapeDataString(options.Owner.Trim())}/{Uri.EscapeDataString(options.Repository.Trim())}";

    // GitHub ignores the label for reporters who cannot triage, which is harmless.
    private static string NewIssue(UpdateCheckOptions options, string label, string title, string body) =>
        $"{RepositoryUrl(options)}/issues/new" +
        $"?labels={Uri.EscapeDataString(label)}" +
        $"&title={Uri.EscapeDataString(title)}" +
        $"&body={Uri.EscapeDataString(body)}";
}
