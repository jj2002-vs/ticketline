using System.Text.RegularExpressions;

namespace Ticketline.Api.Mail.Inbound;

/// <summary>What <see cref="ReplyTextExtractor"/> cut from the end of a message.</summary>
[Flags]
public enum ReplyCut
{
    None = 0,

    /// <summary>Our "type your reply above this line" marker.</summary>
    Marker = 1 << 0,

    /// <summary>An "On … wrote:" line, in one of several languages.</summary>
    WroteLine = 1 << 1,

    /// <summary>"-----Original Message-----" or a translation of it.</summary>
    OriginalMessage = 1 << 2,

    /// <summary>An Outlook "From: / Sent: / To: / Subject:" block.</summary>
    OutlookHeaders = 1 << 3,

    /// <summary>A block of "&gt;" quoted lines running to the end.</summary>
    QuotedBlock = 1 << 4,

    /// <summary>A quoted section recognised in the HTML before it was converted (Gmail, Outlook, Apple Mail, Thunderbird).</summary>
    HtmlQuote = 1 << 5,

    /// <summary>A signature after "-- ", or a "Sent from my phone" line at the end.</summary>
    Signature = 1 << 6,

    /// <summary>Cutting left nothing, so the whole text was kept.</summary>
    FellBackToFullText = 1 << 7,
}

/// <summary>Finds the new part of a reply: the text above the quoted history and signature.</summary>
public static partial class ReplyTextExtractor
{
    /// <summary>
    /// The first line of every outgoing email about a ticket. Everything from this line down is our own earlier
    /// message, so a reply is cut here first.
    /// </summary>
    public const string ReplyMarker = "##- Please type your reply above this line -##";

    /// <summary>The new text of a reply. Never empty when <paramref name="text"/> has any text.</summary>
    public static (string Reply, ReplyCut Cut) Extract(string text, bool isForward = false)
    {
        var normalised = InboundText.NormaliseBody(text);
        if (normalised.Length == 0)
        {
            return ("", ReplyCut.None);
        }

        var lines = normalised.Split('\n').ToList();
        var cut = ReplyCut.None;

        // A forward's quoted part is what the person wants us to see, so only our own marker and the signature go.
        var (quoteStart, quoteCut) = isForward ? FindMarker(lines) : FindQuoteStart(lines);
        if (quoteStart is { } start)
        {
            lines.RemoveRange(start, lines.Count - start);
            cut |= quoteCut;
        }

        if (!isForward && TrailingQuotedBlockStart(lines) is { } quoted)
        {
            lines.RemoveRange(quoted, lines.Count - quoted);
            cut |= ReplyCut.QuotedBlock;
        }

        if (SignatureStart(lines) is { } signature)
        {
            lines.RemoveRange(signature, lines.Count - signature);
            cut |= ReplyCut.Signature;
        }

        var reply = InboundText.NormaliseBody(string.Join('\n', lines));
        return reply.Length > 0 ? (reply, cut) : (normalised, cut | ReplyCut.FellBackToFullText);
    }

    private static (int? Start, ReplyCut Cut) FindMarker(List<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (IsMarker(lines[i]))
            {
                return (QuotePrefixStart(lines, i), ReplyCut.Marker);
            }
        }

        return (null, ReplyCut.None);
    }

    private static (int? Start, ReplyCut Cut) FindQuoteStart(List<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();

            if (IsMarker(line))
            {
                return (QuotePrefixStart(lines, i), ReplyCut.Marker);
            }

            if (OriginalMessagePattern().IsMatch(line))
            {
                return (i, ReplyCut.OriginalMessage);
            }

            // "On Thu, 17 Dec 2026 at 10:15, Priya Shah <priya@example.com> wrote:" is often wrapped over two lines.
            if (WroteLinePattern().IsMatch(line)
                || i + 1 < lines.Count && WroteStartPattern().IsMatch(line) && WroteLinePattern().IsMatch(line + " " + lines[i + 1].Trim()))
            {
                return (i, ReplyCut.WroteLine);
            }

            if (IsOutlookHeaderBlock(lines, i))
            {
                // Outlook on the web puts a line of underscores above the block.
                var start = i > 0 && UnderscoreRulePattern().IsMatch(lines[i - 1].Trim()) ? i - 1 : i;
                return (start, ReplyCut.OutlookHeaders);
            }
        }

        return (null, ReplyCut.None);
    }

    private static bool IsMarker(string line) => line.TrimStart('>', ' ').Contains(ReplyMarker, StringComparison.OrdinalIgnoreCase);

    /// <summary>If the marker is inside a "&gt;" quote, the quote (and the "wrote:" line above it) starts earlier.</summary>
    private static int QuotePrefixStart(List<string> lines, int markerLine)
    {
        if (!lines[markerLine].TrimStart().StartsWith('>'))
        {
            return markerLine;
        }

        var start = markerLine;
        while (start > 0 && (lines[start - 1].TrimStart().StartsWith('>') || lines[start - 1].Trim().Length == 0))
        {
            start--;
        }

        if (start > 0 && WroteLinePattern().IsMatch(lines[start - 1].Trim()))
        {
            start--;
        }
        else if (start > 1 && WroteLinePattern().IsMatch(lines[start - 2].Trim() + " " + lines[start - 1].Trim()))
        {
            start -= 2;
        }

        return start;
    }

    /// <summary>"From:" then, within the next few lines, "Sent:" or "Date:" and "To:" or "Subject:".</summary>
    private static bool IsOutlookHeaderBlock(List<string> lines, int i)
    {
        if (!OutlookFromPattern().IsMatch(lines[i].Trim()))
        {
            return false;
        }

        var window = lines.Skip(i + 1).Take(5).Select(l => l.Trim()).ToList();
        return window.Any(l => OutlookSentPattern().IsMatch(l)) && window.Any(l => OutlookToPattern().IsMatch(l));
    }

    private static int? TrailingQuotedBlockStart(List<string> lines)
    {
        var start = lines.Count;
        var sawQuote = false;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('>'))
            {
                sawQuote = true;
                start = i;
            }
            else if (line.Length == 0)
            {
                continue;
            }
            else
            {
                break;
            }
        }

        if (!sawQuote)
        {
            return null;
        }

        // Take the "wrote:" introduction with the quote it introduces.
        var before = start - 1;
        while (before >= 0 && lines[before].Trim().Length == 0)
        {
            before--;
        }

        return before >= 0 && WroteLinePattern().IsMatch(lines[before].Trim()) ? before : start;
    }

    private static int? SignatureStart(List<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            // The standard delimiter is "-- " (dash dash space); trailing spaces are already trimmed by now.
            if (lines[i] == "--")
            {
                return i;
            }
        }

        // "Sent from my iPhone" and friends, as the last line.
        var last = lines.FindLastIndex(l => l.Trim().Length > 0);
        return last >= 0 && SentFromPattern().IsMatch(lines[last].Trim()) ? last : null;
    }

    [GeneratedRegex(@"^-{2,}\s*(original message|ursprüngliche nachricht|message d'origine|mensaje original|neges wreiddiol|oorspronkelijk bericht|messaggio originale)\s*-{2,}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OriginalMessagePattern();

    /// <summary>"On … wrote:" in English, German, French, Spanish, Welsh, Dutch and Italian.</summary>
    [GeneratedRegex(
        @"^(on\s.{1,250}\swrote|am\s.{1,250}\sschrieb.{0,250}|le\s.{1,250}\sa\s+écrit|el\s.{1,250}\sescribió|ar\s.{1,250}\sysgrifennodd.{0,250}|op\s.{1,250}\sschreef.{0,250}|il\s.{1,250}\sha\s+scritto)\s*:$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WroteLinePattern();

    [GeneratedRegex(@"^(on|am|le|el|ar|op|il)\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WroteStartPattern();

    [GeneratedRegex(@"^\*?(from|von|de|van|da|oddi wrth)\s?\*?\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutlookFromPattern();

    [GeneratedRegex(@"^\*?(sent|date|gesendet|datum|envoyé|date d'envoi|enviado|fecha|anfonwyd|dyddiad|verzonden|inviato)\s?\*?\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutlookSentPattern();

    [GeneratedRegex(@"^\*?(to|an|à|para|at|aan|a|subject|betreff|objet|asunto|pwnc|onderwerp|oggetto)\s?\*?\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutlookToPattern();

    [GeneratedRegex(@"^_{10,}$")]
    private static partial Regex UnderscoreRulePattern();

    [GeneratedRegex(@"^(sent from my \w[\w\s]{0,30}|sent from (outlook|mail) for \w+|get outlook for \w+|von meinem \w+ gesendet|envoyé de mon \w+|enviado desde mi \w+)\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SentFromPattern();
}
