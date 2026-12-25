using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MulticlassRace.Services.Updates;

/// <summary>
/// Turns GitHub release notes, which are written in Markdown, into HTML for the update dialog.
/// The notes come from the network, so raw HTML in them is shown as text and any link or image that
/// is not plain http(s) loses its target; nothing in a release body can run script in the dashboard.
/// The one tag that is understood is &lt;img&gt;, because that is what GitHub writes when a picture is pasted
/// into a release: it is rewritten as a Markdown image, so only its address, text and width survive.
/// </summary>
public static partial class ReleaseNotesMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseTaskLists()
        .UseAutoLinks()
        .DisableHtml()
        .Build();

    public static string ToHtml(string markdown)
    {
        var widths = new Dictionary<string, int>();
        var document = Markdown.Parse(ConvertImageTags(markdown, widths), Pipeline);

        foreach (var link in document.Descendants<LinkInline>())
        {
            if (!IsWebAddress(link.Url))
            {
                link.Url = null;
            }
            else if (link.IsImage && widths.TryGetValue(link.Url!, out var width))
            {
                link.GetAttributes().AddProperty("width", width.ToString(CultureInfo.InvariantCulture));
            }
        }

        foreach (var autoLink in document.Descendants<AutolinkInline>())
        {
            if (autoLink.IsEmail || !IsWebAddress(autoLink.Url))
            {
                autoLink.Url = string.Empty;
            }
        }

        return document.ToHtml(Pipeline);
    }

    private static string ConvertImageTags(string markdown, Dictionary<string, int> widths) =>
        CodeOrImageTag().Replace(markdown, match =>
        {
            if (match.Groups["code"].Success)
            {
                return match.Value;
            }

            var attributes = Attribute().Matches(match.Value)
                .DistinctBy(a => a.Groups["name"].Value.ToLowerInvariant())
                .ToDictionary(a => a.Groups["name"].Value.ToLowerInvariant(), a => WebUtility.HtmlDecode(a.Groups["value"].Value));

            // Anything that could end the Markdown address early is left as text.
            if (!attributes.TryGetValue("src", out var src) || !IsWebAddress(src) || src.Any(c => c is '<' or '>' or '\\' || char.IsWhiteSpace(c)))
            {
                return match.Value;
            }

            if (attributes.TryGetValue("width", out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var width))
            {
                widths[src] = width;
            }

            var alt = UnsafeAltCharacters().Replace(attributes.GetValueOrDefault("alt", string.Empty), " ");
            return $"![{alt}](<{src}>)";
        });

    // Code comes first, so a tag quoted as an example stays an example.
    [GeneratedRegex(@"(?<code>```[\s\S]*?```|`[^`\n]+`)|<img\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex CodeOrImageTag();

    [GeneratedRegex(@"(?<name>[a-z-]+)\s*=\s*""(?<value>[^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();

    [GeneratedRegex(@"[\[\]\\`<>\r\n]")]
    private static partial Regex UnsafeAltCharacters();

    private static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
