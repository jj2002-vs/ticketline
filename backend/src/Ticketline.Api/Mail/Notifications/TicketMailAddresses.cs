using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using MimeKit;
using Ticketline.Api.Mail.Inbound;

namespace Ticketline.Api.Mail.Notifications;

/// <summary>
/// The addresses and IDs that keep a ticket's emails together: the thread's root Message-ID that every email about the
/// ticket replies to, and the ticket's own reply address. Both come from <c>Mail:ReplyTokenKey</c>, so neither can be
/// worked out from the ticket number.
/// </summary>
public sealed class TicketMailAddresses(IOptions<MailOptions> options)
{
    /// <summary>
    /// <c>tl.{ticket}.0.{hex}@{domain}</c>: a fixed ID for the start of the ticket's thread. Every email about the
    /// ticket names it in In-Reply-To and References, so mail apps keep them in one conversation, and a reply that
    /// quotes it leads back to the ticket.
    /// </summary>
    public string RootMessageId(int ticketId)
    {
        var settings = options.Value;
        Span<byte> hash = stackalloc byte[32];
        HMACSHA256.HashData(Key(settings), Encoding.ASCII.GetBytes($"thread:{ticketId}"), hash);
        return $"tl.{ticketId}.0.{Convert.ToHexStringLower(hash[..6])}@{settings.Domain}";
    }

    /// <summary>
    /// Where replies about the ticket should go: the support address plus-addressed with the ticket number and its
    /// token, e.g. <c>support+tl1013.k3j9x2abcd@example.com</c>. Null when <see cref="MailOptions.PlusAddressing"/> is
    /// off, so replies go to the From address.
    /// </summary>
    public string? ReplyAddress(int ticketId)
    {
        var settings = options.Value;
        if (!settings.PlusAddressing)
        {
            return null;
        }

        var local = MailboxAddress.Parse(settings.From!).LocalPart;
        return $"{local}+tl{ticketId}.{ReplyToken.Compute(Key(settings), ticketId)}@{settings.Domain}";
    }

    private static byte[] Key(MailOptions settings) =>
        Encoding.UTF8.GetBytes(settings.ReplyTokenKey ?? throw new InvalidOperationException("Mail:ReplyTokenKey is not configured."));
}
