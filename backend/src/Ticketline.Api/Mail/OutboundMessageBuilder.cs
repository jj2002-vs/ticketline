using MimeKit;
using Ticketline.Api.Mail.Inbound;

namespace Ticketline.Api.Mail;

/// <summary>Turns outbox rows into the message that goes out.</summary>
public static class OutboundMessageBuilder
{
    /// <summary>Between the sections of a merged email.</summary>
    public const string SectionSeparator = "\n\n----\n\n";

    /// <summary>
    /// Builds one message from <paramref name="rows"/>: a single email, or several to the same person about the same
    /// ticket merged together. The first (earliest) row supplies the subject, Message-ID, Reply-To and threading
    /// headers, and the bodies follow in order. An email about a ticket starts with the reply marker
    /// (<see cref="ReplyTextExtractor.ReplyMarker"/>) once, so a reply can be cut from the quoted history below it.
    /// </summary>
    public static MimeMessage Build(IReadOnlyList<OutboundEmail> rows, MailOptions options, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfZero(rows.Count);
        var first = rows[0];

        var message = new MimeMessage
        {
            Subject = MailText.CleanSubject(first.Subject),
            MessageId = first.MessageId,
            Date = now,
            Body = new TextPart("plain")
            {
                Text = (first.TicketId is null ? "" : ReplyTextExtractor.ReplyMarker + "\n\n")
                    + string.Join(SectionSeparator, rows.Select(r => r.TextBody.TrimEnd())),
            },
        };
        message.From.Add(MailboxAddress.Parse(options.From ?? throw new InvalidOperationException("Mail:From is not configured.")));
        message.To.Add(MailboxAddress.Parse(first.RecipientAddress));
        if (first.ReplyTo is { Length: > 0 } replyTo)
        {
            message.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        }

        if (first.InReplyTo is { Length: > 0 } inReplyTo)
        {
            message.InReplyTo = inReplyTo;
            message.References.Add(inReplyTo);
        }

        // Machine-sent: tells well-behaved servers and mail apps not to send out-of-office replies back (RFC 3834,
        // plus Exchange's own header), which is the first defence against mail loops.
        message.Headers.Add("Auto-Submitted", "auto-generated");
        message.Headers.Add("X-Auto-Response-Suppress", "All");

        return message;
    }
}
