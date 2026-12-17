using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using MimeKit;
using Ticketline.Api.Data;

namespace Ticketline.Api.Mail;

/// <summary>An email to queue.</summary>
/// <param name="RecipientAddress">Taken from the recipient's account, never from anything a sender typed.</param>
/// <param name="Kind">What it is, e.g. <c>comment.public</c>.</param>
/// <param name="Subject">Line breaks and control characters are removed.</param>
/// <param name="TextBody">The plain-text body.</param>
/// <param name="RecipientUserId">The recipient's account, if they have one.</param>
/// <param name="TicketId">The ticket it's about, if any.</param>
/// <param name="InReplyTo">The Message-ID of the ticket's earlier email it follows, for threading.</param>
/// <param name="ReplyTo">Where replies should go (a single plain address), e.g. the ticket's own reply address.</param>
/// <param name="CanMerge">
/// Whether it may wait and go out together with other emails to the same person about the same ticket. Only
/// emails about a ticket are merged; turn it off for ones that shouldn't wait, such as SLA escalations.
/// </param>
public sealed record OutgoingEmail(
    string RecipientAddress,
    string Kind,
    string Subject,
    string TextBody,
    Guid? RecipientUserId = null,
    int? TicketId = null,
    string? InReplyTo = null,
    bool CanMerge = true,
    string? ReplyTo = null);

/// <summary>Queues emails to be sent after the current change is saved.</summary>
public interface INotificationOutbox
{
    /// <summary>
    /// Adds the email to the caller's <see cref="TicketlineDbContext"/>, so it's saved by the same
    /// <c>SaveChangesAsync</c> as the change it's about (and discarded with it if that fails).
    /// Returns the queued row, or null while mail is switched off.
    /// </summary>
    Task<OutboundEmail?> EnqueueAsync(OutgoingEmail email, CancellationToken ct = default);
}

public sealed class NotificationOutbox(TicketlineDbContext db, IOptions<MailOptions> options, TimeProvider time)
    : INotificationOutbox
{
    public const int AddressMaxLength = 254;
    public const int KindMaxLength = 50;
    public const int SubjectMaxLength = 200;
    public const int BodyMaxLength = 100_000;
    public const int MessageIdMaxLength = 250;

    public async Task<OutboundEmail?> EnqueueAsync(OutgoingEmail email, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return null;
        }

        var address = email.RecipientAddress.Trim();
        if (!IsPlainAddress(address))
        {
            throw new ArgumentException("The recipient must be a single plain email address.", nameof(email));
        }

        if (email.ReplyTo is not null && !IsPlainAddress(email.ReplyTo))
        {
            throw new ArgumentException("Reply-To must be a single plain email address.", nameof(email));
        }

        if (string.IsNullOrWhiteSpace(email.Kind) || email.Kind.Length > KindMaxLength)
        {
            throw new ArgumentException($"The kind must be 1 to {KindMaxLength} characters.", nameof(email));
        }

        if (email.TextBody.Length > BodyMaxLength)
        {
            throw new ArgumentException($"The body can be at most {BodyMaxLength} characters.", nameof(email));
        }

        if (email.InReplyTo is { Length: > MessageIdMaxLength })
        {
            throw new ArgumentException($"In-Reply-To can be at most {MessageIdMaxLength} characters.", nameof(email));
        }

        var now = time.GetUtcNow();
        var canMerge = email.CanMerge && email.TicketId is not null && settings.Outbox.CoalesceSeconds > 0;
        var notBefore = canMerge ? now.AddSeconds(settings.Outbox.CoalesceSeconds) : now;

        var row = new OutboundEmail
        {
            CreatedAt = now,
            NotBefore = notBefore,
            NextAttemptAt = notBefore,
            RecipientUserId = email.RecipientUserId,
            RecipientAddress = address,
            TicketId = email.TicketId,
            Kind = email.Kind,
            Subject = MailText.CleanSubject(email.Subject),
            TextBody = email.TextBody,
            MessageId = "", // set below, once the hi-lo generator has given the row its ID
            InReplyTo = email.InReplyTo,
            ReplyTo = email.ReplyTo,
            CanMerge = canMerge,
            Status = OutboundEmailStatus.Pending,
        };

        await db.OutboundEmails.AddAsync(row, ct);
        row.MessageId = MessageIdFor(row, settings.Domain!);
        return row;
    }

    private static bool IsPlainAddress(string address) =>
        address.Length <= AddressMaxLength && MailboxAddress.TryParse(address, out var mailbox) && mailbox.Address == address;

    /// <summary><c>tl.{ticket or 0}.{outbox id}.{random}@{domain}</c>: unique, and not guessable from the ticket number alone.</summary>
    private static string MessageIdFor(OutboundEmail row, string domain) =>
        $"tl.{row.TicketId ?? 0}.{row.Id}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}@{domain}";
}

/// <summary>Text clean-up shared by the outbox, the message builder and logging.</summary>
public static partial class MailText
{
    private const int ErrorMaxLength = 500;

    /// <summary>One line with no control characters (no header injection), at most <see cref="NotificationOutbox.SubjectMaxLength"/> characters.</summary>
    public static string CleanSubject(string subject)
    {
        var oneLine = string.Join(' ', subject.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var clean = new string([.. oneLine.Where(c => !char.IsControl(c))]).Trim();
        if (clean.Length == 0)
        {
            return "(no subject)";
        }

        return clean.Length <= NotificationOutbox.SubjectMaxLength ? clean : clean[..(NotificationOutbox.SubjectMaxLength - 1)] + "…";
    }

    /// <summary>
    /// A failure reason that's safe to store and log: email addresses replaced (mail servers often quote the
    /// recipient), one line, at most 500 characters.
    /// </summary>
    public static string SafeError(Exception error)
    {
        var text = error.InnerException is { } inner ? $"{error.Message} {inner.GetType().Name}: {inner.Message}" : error.Message;
        text = EmailAddressPattern().Replace(text, "[address]");
        text = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return text.Length <= ErrorMaxLength ? text : text[..(ErrorMaxLength - 1)] + "…";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"[^\s<>""'@]+@[^\s<>""'@]+")]
    private static partial System.Text.RegularExpressions.Regex EmailAddressPattern();
}
