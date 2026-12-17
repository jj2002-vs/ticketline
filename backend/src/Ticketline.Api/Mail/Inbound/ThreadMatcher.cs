using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ticketline.Api.Mail.Inbound;

/// <summary>Why an inbound email might belong to a ticket, strongest first.</summary>
public enum ThreadMatchReason
{
    /// <summary>In-Reply-To or References names one of our outgoing Message-IDs, which carry the ticket number.</summary>
    MessageReference = 1,

    /// <summary>It was sent to the ticket's plus-address with the right token.</summary>
    ReplyToken = 2,

    /// <summary>The subject has a <c>[TL-n]</c> tag. Anyone can type one, so the sender must also be on the ticket.</summary>
    SubjectTag = 3,
}

/// <summary>A ticket an inbound email may belong to. <see cref="NeedsSenderCheck"/> means it counts only if the sender is on that ticket.</summary>
public sealed record ThreadCandidate(int TicketId, ThreadMatchReason Reason, bool NeedsSenderCheck);

/// <summary>
/// The per-ticket reply token: the first 10 base32 characters of HMAC-SHA256(key, "ticket:{id}"). It goes in the
/// reply address (<c>support+tl{id}.{token}@…</c>) so the address can't be guessed from the ticket number.
/// </summary>
public static partial class ReplyToken
{
    public const int Length = 10;

    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    /// <summary>The token for <paramref name="ticketId"/> under <paramref name="key"/>.</summary>
    public static string Compute(ReadOnlySpan<byte> key, int ticketId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticketId);
        Span<byte> hash = stackalloc byte[32];
        HMACSHA256.HashData(key, Encoding.ASCII.GetBytes($"ticket:{ticketId}"), hash);

        // 10 base32 characters are 50 bits: read them 5 bits at a time from the start of the hash.
        var token = new char[Length];
        for (var i = 0; i < Length; i++)
        {
            var bit = i * 5;
            var value = ((hash[bit / 8] << 8) | hash[bit / 8 + 1]) >> (11 - bit % 8) & 0x1F;
            token[i] = Alphabet[value];
        }

        return new string(token);
    }

    /// <summary>True when <paramref name="token"/> looks like a token: 10 lowercase base32 characters.</summary>
    public static bool IsWellFormed(string? token) => token is { Length: Length } && TokenPattern().IsMatch(token);

    /// <summary>Compares two tokens in constant time, so the comparison doesn't reveal how much of a guess was right.</summary>
    public static bool FixedTimeEquals(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
    }

    [GeneratedRegex("^[a-z2-7]{10}$")]
    private static partial Regex TokenPattern();
}

/// <summary>
/// Works out which tickets an inbound email may belong to, from its headers alone. Lookups that need the database
/// (other people's Message-IDs we've stored, whether a ticket exists, its reply token) are left to the caller: the
/// token through a delegate, the stored IDs through <see cref="ParsedInboundEmail.ReferencedMessageIds"/>.
/// </summary>
public static partial class ThreadMatcher
{
    /// <summary>
    /// Candidates in the order they should be tried: Message-ID references (In-Reply-To first), then reply tokens,
    /// then the subject tag. Each (ticket, reason) appears once.
    /// </summary>
    /// <param name="email">The parsed email.</param>
    /// <param name="ourDomain">Our mail domain (<c>Mail:Domain</c>); IDs and addresses on any other domain are ignored.</param>
    /// <param name="expectedReplyToken">
    /// The token a ticket's reply address should carry, or null when there's no such ticket. Typically
    /// <c>id =&gt; ticketExists(id) ? ReplyToken.Compute(key, id) : null</c>.
    /// </param>
    public static IReadOnlyList<ThreadCandidate> FindCandidates(
        ParsedInboundEmail email, string ourDomain, Func<int, string?> expectedReplyToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ourDomain);
        var candidates = new List<ThreadCandidate>();

        foreach (var id in email.ReferencedMessageIds)
        {
            if (TicketIdFromOurMessageId(id, ourDomain) is { } ticketId)
            {
                Add(new ThreadCandidate(ticketId, ThreadMatchReason.MessageReference, NeedsSenderCheck: false));
            }
        }

        foreach (var claim in email.ReplyTokens)
        {
            if (!string.Equals(claim.Domain, ourDomain, StringComparison.OrdinalIgnoreCase) || !ReplyToken.IsWellFormed(claim.Token))
            {
                continue;
            }

            if (ReplyToken.FixedTimeEquals(expectedReplyToken(claim.TicketId), claim.Token))
            {
                Add(new ThreadCandidate(claim.TicketId, ThreadMatchReason.ReplyToken, NeedsSenderCheck: false));
            }
        }

        if (email.SubjectTicketTag is { } tagged)
        {
            Add(new ThreadCandidate(tagged, ThreadMatchReason.SubjectTag, NeedsSenderCheck: true));
        }

        return candidates;

        void Add(ThreadCandidate candidate)
        {
            if (!candidates.Any(c => c.TicketId == candidate.TicketId && c.Reason == candidate.Reason))
            {
                candidates.Add(candidate);
            }
        }
    }

    /// <summary>
    /// The ticket number in one of our own Message-IDs (<c>tl.{ticket}.{outbox}.{random}@{domain}</c>), or null for
    /// anything else, including our IDs for emails that weren't about a ticket (ticket 0).
    /// </summary>
    public static int? TicketIdFromOurMessageId(string? messageId, string ourDomain)
    {
        if (messageId is null)
        {
            return null;
        }

        var match = OurMessageIdPattern().Match(messageId.Trim().Trim('<', '>'));
        if (!match.Success || !string.Equals(match.Groups["domain"].Value, ourDomain, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return int.TryParse(match.Groups["ticket"].ValueSpan, out var ticketId) && ticketId > 0 ? ticketId : null;
    }

    [GeneratedRegex(@"^tl\.(?<ticket>\d{1,9})\.(?<outbox>\d{1,19})\.(?<random>[0-9a-f]{8,32})@(?<domain>[A-Za-z0-9.-]{1,253})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OurMessageIdPattern();
}
