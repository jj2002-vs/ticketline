using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Ticketline.Api.Mail.Inbound;

/// <summary>
/// Turns an HTML email into plain text. Email HTML is never shown, so there's nothing to sanitise for display: the
/// point is readable text. Quoted history that mail apps mark up in the HTML is found here, before it's flattened.
/// </summary>
public static class HtmlToText
{
    /// <summary>Elements that start a quoted earlier message, in the main mail apps' markup.</summary>
    private const string QuoteSelector =
        "div.gmail_quote, blockquote.gmail_quote, #divRplyFwdMsg, #appendonsend, div.moz-cite-prefix, "
        + "blockquote[type=cite], div.yahoo_quoted, #mail-editor-reference-message-container";

    private static readonly HashSet<string> Dropped =
        new(StringComparer.OrdinalIgnoreCase) { "head", "title", "style", "script", "noscript", "template", "img", "svg", "picture", "video", "audio", "object", "iframe", "form", "button", "input", "select", "textarea" };

    /// <summary>Elements with space above and below, like paragraphs: a blank line either side.</summary>
    private static readonly HashSet<string> SpacedBlocks =
        new(StringComparer.OrdinalIgnoreCase) { "p", "blockquote", "pre", "table", "ul", "ol", "dl", "h1", "h2", "h3", "h4", "h5", "h6" };

    /// <summary>Elements that start on a new line but, as in a browser, with no gap (consecutive divs read as lines).</summary>
    private static readonly HashSet<string> LineBlocks =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "div", "section", "article", "header", "footer", "main", "aside", "nav", "thead", "tbody", "tfoot", "tr", "dt", "dd",
            "address", "figure", "figcaption", "center",
        };

    /// <summary>
    /// The text of <paramref name="html"/>, and the text above the first quoted section (null when no quoted section
    /// was found).
    /// </summary>
    public static (string Text, string? ReplyText) Convert(string html)
    {
        var parser = new HtmlParser(new HtmlParserOptions { IsScripting = false });
        var full = parser.ParseDocument(html);
        var text = Render(full.Body);

        var reply = parser.ParseDocument(html);
        var quote = reply.Body?.QuerySelector(QuoteSelector);
        if (quote is null)
        {
            return (text, null);
        }

        RemoveFrom(quote);
        return (text, Render(reply.Body));
    }

    /// <summary>Removes <paramref name="start"/> and everything after it in document order.</summary>
    private static void RemoveFrom(INode start)
    {
        // At every level from the quote up to <body>, what follows goes; the ancestors stay, since they hold the
        // reply written above the quote.
        for (INode? node = start; node is not null and not IElement { LocalName: "body" }; node = node.Parent)
        {
            while (node.NextSibling is { } later)
            {
                later.RemoveFromParent();
            }
        }

        start.RemoveFromParent();
    }

    private static string Render(IElement? body)
    {
        if (body is null)
        {
            return "";
        }

        var output = new StringBuilder();
        Walk(body, output, preformatted: false);
        return InboundText.NormaliseBody(output.ToString());
    }

    private static void Walk(INode node, StringBuilder output, bool preformatted)
    {
        foreach (var child in node.ChildNodes)
        {
            switch (child)
            {
                case IText text:
                    AppendText(output, text.Data, preformatted);
                    break;

                case IElement element:
                    WalkElement(element, output, preformatted);
                    break;
            }
        }
    }

    private static void WalkElement(IElement element, StringBuilder output, bool preformatted)
    {
        var name = element.LocalName;
        if (Dropped.Contains(name) || IsHidden(element))
        {
            return;
        }

        switch (name)
        {
            case "br":
                output.Append('\n');
                return;

            case "hr":
                NewBlock(output);
                output.Append("----");
                NewBlock(output);
                return;

            case "li":
                NewLine(output);
                output.Append("- ");
                Walk(element, output, preformatted);
                NewLine(output);
                return;

            case "td" or "th":
                Walk(element, output, preformatted);
                output.Append(' ');
                return;

            case "a":
                var before = output.Length;
                Walk(element, output, preformatted);
                AppendLinkTarget(element, output, before);
                return;
        }

        var spaced = SpacedBlocks.Contains(name);
        var line = LineBlocks.Contains(name);
        if (spaced)
        {
            NewBlock(output);
        }
        else if (line)
        {
            NewLine(output);
        }

        Walk(element, output, preformatted || name == "pre");

        if (spaced)
        {
            NewBlock(output);
        }
        else if (line)
        {
            NewLine(output);
        }
    }

    /// <summary>Writes a link as "text (url)" when the address adds something; mail tracking and <c>cid:</c> links are left out.</summary>
    private static void AppendLinkTarget(IElement link, StringBuilder output, int textStart)
    {
        var href = link.GetAttribute("href")?.Trim();
        if (string.IsNullOrEmpty(href)
            || !(href.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var shown = output.ToString(textStart, output.Length - textStart).Trim();
        var target = href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? href[7..] : href;
        if (shown.Length == 0)
        {
            output.Append(target);
        }
        else if (!string.Equals(shown, target, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(shown, href, StringComparison.OrdinalIgnoreCase))
        {
            output.Append(" (").Append(target).Append(')');
        }
    }

    private static bool IsHidden(IElement element)
    {
        if (element.HasAttribute("hidden"))
        {
            return true;
        }

        var style = element.GetAttribute("style");
        return style is not null
            && (style.Replace(" ", "", StringComparison.Ordinal).Contains("display:none", StringComparison.OrdinalIgnoreCase)
                || style.Replace(" ", "", StringComparison.Ordinal).Contains("visibility:hidden", StringComparison.OrdinalIgnoreCase));
    }

    private static void AppendText(StringBuilder output, string text, bool preformatted)
    {
        if (preformatted)
        {
            output.Append(text);
            return;
        }

        // Outside <pre>, runs of whitespace (including the source's line breaks and &nbsp;) are one space.
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                if (output.Length > 0 && output[^1] is not (' ' or '\n'))
                {
                    output.Append(' ');
                }
            }
            else
            {
                output.Append(c);
            }
        }
    }

    private static void NewLine(StringBuilder output)
    {
        TrimTrailingSpaces(output);
        if (output.Length > 0 && output[^1] != '\n')
        {
            output.Append('\n');
        }
    }

    private static void NewBlock(StringBuilder output)
    {
        NewLine(output);
        if (output.Length > 1 && output[^2] != '\n')
        {
            output.Append('\n');
        }
    }

    private static void TrimTrailingSpaces(StringBuilder output)
    {
        while (output.Length > 0 && output[^1] == ' ')
        {
            output.Length--;
        }
    }
}
