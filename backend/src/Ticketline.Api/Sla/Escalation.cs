using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Sla;

public enum EscalationKind
{
    /// <summary>The clock passed its at-risk threshold.</summary>
    AtRisk,

    /// <summary>The clock passed its due time without being met.</summary>
    Breached,
}

/// <summary>
/// Something the sweep flagged about a ticket's SLA. Each (ticket, clock, kind) happens at most once,
/// and the row doubles as the team lead's notification.
/// </summary>
public sealed class Escalation
{
    public long Id { get; set; }

    public int TicketId { get; set; }
    public Ticket Ticket { get; private set; } = null!;

    public EscalationKind Kind { get; set; }

    public ClockKind ClockKind { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>The team lead told about it, if the ticket's team has one.</summary>
    public Guid? NotifiedUserId { get; set; }
    public AppUser? NotifiedUser { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; set; }

    /// <summary>On a breach the priority is raised one level; these record the change for the audit trail.</summary>
    public Priority? PriorityBefore { get; set; }
    public Priority? PriorityAfter { get; set; }
}
