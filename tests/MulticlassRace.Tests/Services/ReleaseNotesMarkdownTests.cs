using MulticlassRace.Services.Updates;

namespace MulticlassRace.Tests.Services;

public class ReleaseNotesMarkdownTests
{
    [Fact]
    public void ToHtml_FormatsHeadingsListsAndEmphasis()
    {
        var html = ReleaseNotesMarkdown.ToHtml("## What's new\n\n- **Safety car** fix\n- `code` sample\n");

        Assert.Contains("<h2", html);
        Assert.Contains("<ul>", html);
        Assert.Contains("<strong>Safety car</strong>", html);
        Assert.Contains("<code>code</code>", html);
    }

    [Fact]
    public void ToHtml_ShowsRawHtmlAsText()
    {
        var html = ReleaseNotesMarkdown.ToHtml("<script>alert(1)</script> <img src=x onerror=alert(1)>");

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void ToHtml_KeepsWebLinksAndDropsOtherSchemes()
    {
        var html = ReleaseNotesMarkdown.ToHtml(
            "[release](https://github.com/o/r/releases) [bad](javascript:alert(1)) ![pic](file:///C:/x.png)");

        Assert.Contains("href=\"https://github.com/o/r/releases\"", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("file:", html);
    }

    [Fact]
    public void ToHtml_ShowsImages_AsMarkdownOrAsTheTagGitHubWrites()
    {
        const string url = "https://github.com/user-attachments/assets/0b1c";
        var html = ReleaseNotesMarkdown.ToHtml(
            $"![Markdown]({url}1)\n\n<img width=\"640\" height=\"360\" alt=\"New [grid]\" src=\"{url}2\" />\n");

        Assert.Contains($"<img src=\"{url}1\"", html);
        Assert.Contains($"<img src=\"{url}2\"", html);
        Assert.Contains("width=\"640\"", html);
        Assert.DoesNotContain("&lt;img", html);
    }

    [Theory]
    [InlineData("<img src=\"javascript:alert(1)\">")]
    [InlineData("<img src=\"file:///C:/x.png\">")]
    [InlineData("<img src=\"https://a.b/x.png>) <script>\">")]
    [InlineData("`<img src=\"https://a.b/x.png\">`")]
    [InlineData("```\n<img src=\"https://a.b/x.png\">\n```")]
    public void ToHtml_LeavesOtherImageTagsAsText(string markdown)
    {
        var html = ReleaseNotesMarkdown.ToHtml(markdown);

        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<script", html);
    }

    [Fact]
    public void ToHtml_KeepsOnlyKnownImageAttributes()
    {
        var html = ReleaseNotesMarkdown.ToHtml(
            "<img src=\"https://a.b/x.png\" onerror=\"alert(1)\" width=\"9 onload=x\" alt=\"&quot; onload=&quot;alert(1)\">");

        Assert.Contains("<img src=\"https://a.b/x.png\"", html);
        Assert.DoesNotContain("onerror", html);
        Assert.DoesNotContain("width", html);
        Assert.DoesNotContain("\" onload", html);
    }
}
