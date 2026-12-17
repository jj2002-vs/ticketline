namespace Ticketline.Api.Mail.Inbound;

/// <summary>What was wrong with a message. The first group stops the body being processed at all.</summary>
[Flags]
public enum InboundProblems
{
    None = 0,

    /// <summary>The raw message is over <see cref="InboundLimits.MaxRawBytes"/>.</summary>
    TooLarge = 1 << 0,

    /// <summary>More MIME entities than <see cref="InboundLimits.MaxParts"/>.</summary>
    TooManyParts = 1 << 1,

    /// <summary>MIME entities nested deeper than <see cref="InboundLimits.MaxDepth"/>.</summary>
    TooDeep = 1 << 2,

    /// <summary>More headers than <see cref="InboundLimits.MaxHeaders"/>.</summary>
    TooManyHeaders = 1 << 3,

    /// <summary>A header longer than <see cref="InboundLimits.MaxHeaderLength"/>.</summary>
    HeaderTooLong = 1 << 4,

    /// <summary>The input couldn't be read as an email at all.</summary>
    Malformed = 1 << 5,

    /// <summary>No usable From address.</summary>
    NoSender = 1 << 6,

    // Reported, but the message is still usable.

    /// <summary>The text or reply was longer than <see cref="InboundLimits.MaxBodyCharacters"/> and was cut.</summary>
    BodyTruncated = 1 << 10,

    /// <summary>
    /// A subject or display name decoded to something with line breaks or control characters, which would let it
    /// add headers if it were ever echoed into an outgoing email. Those characters were removed.
    /// </summary>
    HeaderInjection = 1 << 11,

    /// <summary>A body part couldn't be decoded (a bad charset or broken encoding); the text may be incomplete.</summary>
    BodyUndecodable = 1 << 12,

    /// <summary>Some addresses couldn't be used and were left out.</summary>
    InvalidAddress = 1 << 13,
}

/// <summary>Why a message looks machine-sent. Several can apply at once.</summary>
[Flags]
public enum InboundAutomation
{
    None = 0,

    /// <summary><c>Auto-Submitted</c> is present and isn't <c>no</c> (RFC 3834).</summary>
    AutoSubmitted = 1 << 0,

    /// <summary><c>Precedence: bulk</c>, <c>junk</c> or <c>list</c>.</summary>
    BulkPrecedence = 1 << 1,

    /// <summary><c>X-Autoreply</c> or <c>X-Autorespond</c> headers.</summary>
    AutoReplyHeader = 1 << 2,

    /// <summary>A subject like "Automatic reply:" or "Out of Office".</summary>
    AutoReplySubject = 1 << 3,

    /// <summary><c>List-Id</c> or <c>List-Unsubscribe</c>: mail from a mailing list or newsletter.</summary>
    MailingList = 1 << 4,

    /// <summary>A delivery failure report (bounce).</summary>
    Bounce = 1 << 5,
}

/// <summary>An address with its display name cleaned to one safe line.</summary>
public sealed record InboundAddress(string Address, string? DisplayName);

/// <summary>A <c>support+tl{id}.{token}@domain</c> recipient: a claim to be a reply to that ticket, not yet checked.</summary>
public sealed record ReplyTokenClaim(int TicketId, string Token, string Domain);

/// <summary>What a delivery failure report says, for marking the outgoing email it's about.</summary>
public sealed record BounceReport(
    string? FinalRecipient,
    string? Action,
    string? Status,
    string? Diagnostic,
    string? OriginalMessageId)
{
    /// <summary>A permanent failure (5.x.x), as opposed to a delay or temporary one.</summary>
    public bool IsPermanent => Status?.StartsWith('5') == true || Action is "failed" && Status is null;
}

/// <summary>An attachment's details. The content isn't held as bytes; <see cref="OpenContent"/> decodes it on demand.</summary>
public sealed record InboundAttachment(
    string FileName,
    string ContentType,
    long SizeBytes,
    bool IsInline,
    string? ContentId,
    Func<Stream> OpenContent);

/// <summary>
/// One inbound email, read into plain values: who it's from and to, threading headers, the text with and without the
/// quoted history, attachments, and whether it looks machine-sent. Nothing here is trusted yet: matching it to a
/// ticket and deciding who may post are the caller's job.
/// </summary>
public sealed record ParsedInboundEmail
{
    public InboundProblems Problems { get; init; }

    /// <summary>True when no structural problem stopped the message being read; check <see cref="Problems"/> for the rest.</summary>
    public bool IsUsable => (Problems & FatalProblems) == 0;

    /// <summary>The problems that stop a message being used.</summary>
    public const InboundProblems FatalProblems =
        InboundProblems.TooLarge | InboundProblems.TooManyParts | InboundProblems.TooDeep | InboundProblems.TooManyHeaders
        | InboundProblems.HeaderTooLong | InboundProblems.Malformed | InboundProblems.NoSender;

    public InboundAddress? From { get; init; }
    public IReadOnlyList<InboundAddress> ReplyTo { get; init; } = [];
    public IReadOnlyList<InboundAddress> To { get; init; } = [];
    public IReadOnlyList<InboundAddress> Cc { get; init; } = [];

    /// <summary>The subject on one line, with control characters removed; empty when there wasn't one.</summary>
    public string Subject { get; init; } = "";

    /// <summary>The subject without reply and forward prefixes (Re:, Fwd:, AW:, SV: …) or the <c>[TL-n]</c> tag.</summary>
    public string NormalisedSubject { get; init; } = "";

    /// <summary>The ticket number from a <c>[TL-1234]</c> tag in the subject. Anyone can type one, so it's only a hint.</summary>
    public int? SubjectTicketTag { get; init; }

    /// <summary>True when the subject or body says this is a forward, so the forwarded text is the content.</summary>
    public bool IsForward { get; init; }

    /// <summary>Without angle brackets, as MimeKit gives them.</summary>
    public string? MessageId { get; init; }
    public string? InReplyTo { get; init; }
    public IReadOnlyList<string> References { get; init; } = [];

    /// <summary>In-Reply-To first, then References from the most recent back, without duplicates: the order to look them up in.</summary>
    public IReadOnlyList<string> ReferencedMessageIds { get; init; } = [];

    /// <summary>Plus-addressed recipients on any domain; <see cref="ThreadMatcher"/> keeps only ours.</summary>
    public IReadOnlyList<ReplyTokenClaim> ReplyTokens { get; init; } = [];

    /// <summary>The whole message as plain text (from text/plain, or converted from HTML), cleaned.</summary>
    public string Text { get; init; } = "";

    /// <summary>The new part only: <see cref="Text"/> without the quoted history and signature. Never empty when <see cref="Text"/> isn't.</summary>
    public string ReplyText { get; init; } = "";

    /// <summary>What cut <see cref="ReplyText"/> short, for the record.</summary>
    public ReplyCut ReplyCut { get; init; }

    public IReadOnlyList<InboundAttachment> Attachments { get; init; } = [];

    public InboundAutomation Automation { get; init; }

    /// <summary>
    /// Any sign the message was machine-sent, including mailing lists. The design lets list mail from a known user
    /// through, so callers that need that check <see cref="Automation"/> for <see cref="InboundAutomation.MailingList"/> alone.
    /// </summary>
    public bool IsAutoReply => (Automation & ~InboundAutomation.Bounce) != 0;

    public bool IsBounce => Automation.HasFlag(InboundAutomation.Bounce);

    /// <summary>Set when <see cref="IsBounce"/> and the report could be read.</summary>
    public BounceReport? Bounce { get; init; }
}
