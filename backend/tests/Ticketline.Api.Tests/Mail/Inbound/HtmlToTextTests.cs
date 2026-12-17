using Ticketline.Api.Mail.Inbound;

namespace Ticketline.Api.Tests.Mail.Inbound;

public sealed class HtmlToTextTests
{
    [Fact]
    public void Blocks_lists_and_line_breaks_become_lines()
    {
        var (text, reply) = HtmlToText.Convert("<h1>Title</h1><p>First<br>second</p><ol><li>one</li><li>two</li></ol><div>end</div>");

        Assert.Equal("Title\n\nFirst\nsecond\n\n- one\n- two\n\nend", text);
        Assert.Null(reply);
    }

    [Fact]
    public void Links_show_their_address_only_when_it_adds_something()
    {
        var (text, _) = HtmlToText.Convert(
            "<p><a href=\"https://a.example/x\">the guide</a>, <a href=\"https://a.example/y\">https://a.example/y</a>, "
            + "<a href=\"mailto:it@contoso.example\">it@contoso.example</a>, <a href=\"javascript:alert(1)\">bad</a>, <a href=\"cid:x\">cid</a></p>");

        Assert.Equal("the guide (https://a.example/x), https://a.example/y, it@contoso.example, bad, cid", text);
    }

    [Fact]
    public void Scripts_styles_images_and_hidden_elements_are_dropped()
    {
        var (text, _) = HtmlToText.Convert(
            "<style>p{}</style><script>evil()</script><p>Visible</p><img src=x alt=pic><span style=\"display: none\">secret</span><div hidden>also</div>");

        Assert.Equal("Visible", text);
    }

    [Fact]
    public void Preformatted_text_keeps_its_spacing()
    {
        var (text, _) = HtmlToText.Convert("<pre>col1    col2\n  indented</pre>");

        Assert.Equal("col1    col2\n  indented", text);
    }

    [Theory]
    [InlineData("<div>New</div><div class=\"gmail_quote\">On … wrote:<blockquote>old</blockquote></div>")]
    [InlineData("<div>New</div><div id=\"appendonsend\"></div><hr><div id=\"divRplyFwdMsg\">From: x</div><div>old</div>")]
    [InlineData("<div>New</div><blockquote type=\"cite\">old</blockquote>")]
    [InlineData("<div>New</div><div class=\"moz-cite-prefix\">On 17/12 x wrote:</div><blockquote type=\"cite\">old</blockquote>")]
    [InlineData("<div><div>New</div><div class=\"yahoo_quoted\">old</div><div>after the quote</div></div>")]
    public void Quoted_sections_are_found_in_each_mail_apps_markup(string html)
    {
        var (text, reply) = HtmlToText.Convert(html);

        Assert.Equal("New", reply);
        Assert.Contains("old", text);
    }

    [Fact]
    public void Whitespace_from_the_source_collapses_like_a_browser_shows_it()
    {
        var (text, _) = HtmlToText.Convert("<p>\n   lots    of\n\n   space  </p>");

        Assert.Equal("lots of space", text);
    }

    [Fact]
    public void Broken_html_still_gives_text()
    {
        var (text, _) = HtmlToText.Convert("<p>unclosed <b>bold <div>nested</p></span>&amp; done &nbsp;&#x41;");

        Assert.Equal("unclosed bold\n\nnested\n\n& done A", text);
    }
}
