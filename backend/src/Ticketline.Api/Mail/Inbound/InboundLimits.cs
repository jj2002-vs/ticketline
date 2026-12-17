namespace Ticketline.Api.Mail.Inbound;

/// <summary>
/// Ceilings that keep a hostile or broken email from costing much. A message over a structural limit (size, parts,
/// depth, headers) is reported and its body isn't processed; a body over <see cref="MaxBodyCharacters"/> is cut short.
/// </summary>
public sealed record InboundLimits
{
    /// <summary>The defaults: generous for real mail, small enough that a mail bomb is cheap to refuse.</summary>
    public static InboundLimits Default { get; } = new();

    /// <summary>The whole raw message. Larger ones aren't parsed at all.</summary>
    public long MaxRawBytes { get; init; } = 25 * 1024 * 1024;

    /// <summary>MIME entities in the message, counting those inside forwarded messages.</summary>
    public int MaxParts { get; init; } = 100;

    /// <summary>How deeply MIME entities may nest; the message's own body is depth 1.</summary>
    public int MaxDepth { get; init; } = 10;

    /// <summary>Headers across the message and all its parts.</summary>
    public int MaxHeaders { get; init; } = 500;

    /// <summary>Raw bytes in any one header, including folding.</summary>
    public int MaxHeaderLength { get; init; } = 16 * 1024;

    /// <summary>Characters kept of the message text and of the reply; anything longer is cut with a note.</summary>
    public int MaxBodyCharacters { get; init; } = 100_000;

    /// <summary>HTML characters converted to text; longer HTML is cut before it's parsed.</summary>
    public int MaxHtmlCharacters { get; init; } = 2_000_000;

    /// <summary>Message IDs kept from References (the most recent ones).</summary>
    public int MaxReferences { get; init; } = 100;
}
