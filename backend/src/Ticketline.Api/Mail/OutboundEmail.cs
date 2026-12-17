namespace Ticketline.Api.Mail;

public enum OutboundEmailStatus
{
    /// <summary>Waiting to be sent: queued, or back after a failed try.</summary>
    Pending,

    /// <summary>Claimed by a sender, which holds it until <see cref="OutboundEmail.LockedUntil"/>.</summary>
    Sending,

    /// <summary>Accepted by the mail server.</summary>
    Sent,

    /// <summary>Given up on: the server refused it for good, or it ran out of tries.</summary>
    Failed,

    /// <summary>Went out as part of another email to the same person about the same ticket (<see cref="OutboundEmail.MergedIntoId"/>).</summary>
    Merged,
}

/// <summary>
/// One email in the outbox. Rows are written in the same transaction as the change they're about, so an email is
/// queued exactly when its change is saved, and the <see cref="OutboxDispatcher"/> sends them afterwards.
/// </summary>
public sealed class OutboundEmail
{
    /// <summary>Assigned when the row is queued (hi-lo), so the Message-ID can include it before anything is saved.</summary>
    public long Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The earliest it may go out. Mergeable emails wait for the merge window so later ones can join them.</summary>
    public DateTimeOffset NotBefore { get; set; }

    /// <summary>The account it's for, if any. The address is copied at queue time and is what's used.</summary>
    public Guid? RecipientUserId { get; set; }

    public required string RecipientAddress { get; set; }

    /// <summary>The ticket it's about, if any. Emails are only merged within one ticket.</summary>
    public int? TicketId { get; set; }

    /// <summary>What it is, e.g. <c>comment.public</c>; used for merging rules, reporting and (later) preferences.</summary>
    public required string Kind { get; set; }

    public required string Subject { get; set; }

    public required string TextBody { get; set; }

    /// <summary>Fixed when queued, so a retry or a re-send after a crash carries the same ID and mail apps de-duplicate it.</summary>
    public required string MessageId { get; set; }

    /// <summary>The Message-ID this replies to, so mail apps thread it under the ticket's earlier emails.</summary>
    public string? InReplyTo { get; set; }

    /// <summary>Where replies go, e.g. the ticket's own plus-address; null replies to the From address.</summary>
    public string? ReplyTo { get; set; }

    /// <summary>Whether it may be merged with other emails to the same person about the same ticket.</summary>
    public bool CanMerge { get; set; }

    public OutboundEmailStatus Status { get; set; }

    /// <summary>Tries started so far. Counted when a sender claims the row, so a crash mid-send still uses one up.</summary>
    public int Attempts { get; set; }

    /// <summary>When it's next eligible to be claimed.</summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>While Sending: when the claim runs out and another sender may take the row back.</summary>
    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>While Sending: which claim holds the row, so a sender whose claim ran out can't overwrite a newer one.</summary>
    public Guid? LeaseId { get; set; }

    /// <summary>Why the last try failed, shortened and with email addresses removed.</summary>
    public string? LastError { get; set; }

    /// <summary>When the last try failed (for the admin Email page).</summary>
    public DateTimeOffset? LastFailedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>For a Merged row: the email it went out in.</summary>
    public long? MergedIntoId { get; set; }
}
