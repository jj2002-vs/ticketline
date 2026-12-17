namespace Ticketline.Api.Live;

/// <summary>The kinds of change the live stream reports. Each is a hint to refetch, never the data itself.</summary>
public static class LiveEventKinds
{
    public const string TicketCreated = "ticket.created";
    public const string TicketUpdated = "ticket.updated";
    public const string TicketClosed = "ticket.closed";
    public const string CommentAdded = "comment.added";
    public const string CommentEdited = "comment.edited";
    public const string CommentDeleted = "comment.deleted";
    public const string SlaChanged = "sla.changed";
    public const string EscalationCreated = "escalation.created";

    /// <summary>Sent to one connection when it fell behind and events were dropped: refetch everything.</summary>
    public const string Resync = "resync";
}

/// <summary>Which ticket fields a <see cref="LiveEventKinds.TicketUpdated"/> event says changed.</summary>
public static class LiveTicketFields
{
    public const string Status = "status";
    public const string Priority = "priority";
    public const string Assignee = "assignee";
    public const string Team = "team";
    public const string Details = "details";
}

/// <summary>Who may receive an event.</summary>
public enum LiveAudience
{
    /// <summary>Agents and admins, and the ticket's requester.</summary>
    TicketParticipants,

    /// <summary>Agents and admins only (internal notes, SLA state).</summary>
    Agents,

    /// <summary>One person (an escalation's notified lead).</summary>
    Recipient,
}

/// <summary>A signed-in connection's identity, used to decide which events it receives.</summary>
public readonly record struct LiveViewer(Guid UserId, bool IsAgent);

/// <summary>
/// One change, as published inside the API. Only <see cref="Payload"/> leaves the server: the requester and
/// recipient decide who receives it but are never sent.
/// </summary>
public sealed record LiveEvent(string Kind, LiveAudience Audience, DateTimeOffset At)
{
    /// <summary>Set by the bus when it's published; increases with every event.</summary>
    public long Id { get; init; }

    public int? TicketId { get; init; }

    public Guid? ActorId { get; init; }

    public string? ActorName { get; init; }

    /// <summary>For ticket.updated: which kinds of field changed (names only, no values).</summary>
    public IReadOnlyList<string>? Fields { get; init; }

    /// <summary>The ticket's requester, for <see cref="LiveAudience.TicketParticipants"/>. Never sent.</summary>
    public Guid? RequesterId { get; init; }

    /// <summary>The only person who receives a <see cref="LiveAudience.Recipient"/> event. Never sent.</summary>
    public Guid? RecipientId { get; init; }

    public bool IsVisibleTo(LiveViewer viewer) => Audience switch
    {
        LiveAudience.Agents => viewer.IsAgent,
        LiveAudience.TicketParticipants => viewer.IsAgent || (RequesterId is { } requester && requester == viewer.UserId),
        LiveAudience.Recipient => RecipientId is { } recipient && recipient == viewer.UserId,
        _ => false,
    };

    public LivePayload Payload => new(Id, Kind, TicketId, ActorId, ActorName, At, Fields);
}

/// <summary>What a browser receives for one event.</summary>
public sealed record LivePayload(
    long Id,
    string Kind,
    int? TicketId,
    Guid? ActorId,
    string? ActorName,
    DateTimeOffset At,
    IReadOnlyList<string>? Fields);
