namespace Ticketline.Api.Tickets;

public enum StatusChangeError
{
    None,

    /// <summary>No one can make this move, e.g. anything out of Closed.</summary>
    NotAllowedFromCurrentStatus,

    /// <summary>Agents can make this move, but staff can't.</summary>
    NotAllowedForRole,

    /// <summary>Resolving, or closing without resolving first, needs a note saying why.</summary>
    ResolutionRequired,
}

/// <summary>Which status changes are allowed, and who can make them.</summary>
public static class TicketWorkflow
{
    private static readonly Dictionary<TicketStatus, TicketStatus[]> Transitions = new()
    {
        [TicketStatus.New] = [TicketStatus.Open, TicketStatus.Pending, TicketStatus.Resolved, TicketStatus.Closed],
        [TicketStatus.Open] = [TicketStatus.Pending, TicketStatus.Resolved, TicketStatus.Closed],
        [TicketStatus.Pending] = [TicketStatus.Open, TicketStatus.Resolved, TicketStatus.Closed],
        [TicketStatus.Resolved] = [TicketStatus.Open, TicketStatus.Closed],
        [TicketStatus.Closed] = [],
    };

    /// <summary>
    /// Statuses of tickets still being worked on: the queue's open tickets, and the only ones whose SLA clocks can
    /// still be at risk or breach.
    /// </summary>
    public static readonly TicketStatus[] ActiveStatuses = [TicketStatus.New, TicketStatus.Open, TicketStatus.Pending];

    /// <summary>How long a Resolved ticket waits for the requester before it closes by itself.</summary>
    public static readonly TimeSpan AutoCloseAfter = TimeSpan.FromDays(7);

    public static StatusChangeError Check(TicketStatus from, TicketStatus to, bool isAgent, string? resolution)
    {
        if (!Transitions[from].Contains(to))
        {
            return StatusChangeError.NotAllowedFromCurrentStatus;
        }

        if (!isAgent && !StaffCanMove(from, to))
        {
            return StatusChangeError.NotAllowedForRole;
        }

        if (isAgent && NeedsResolution(from, to) && string.IsNullOrWhiteSpace(resolution))
        {
            return StatusChangeError.ResolutionRequired;
        }

        return StatusChangeError.None;
    }

    // Staff can reopen a fix that didn't work, confirm a fix (Resolved → Closed),
    // or withdraw their own ticket at any point.
    private static bool StaffCanMove(TicketStatus from, TicketStatus to) =>
        (from == TicketStatus.Resolved && to == TicketStatus.Open) || to == TicketStatus.Closed;

    private static bool NeedsResolution(TicketStatus from, TicketStatus to) =>
        to == TicketStatus.Resolved || (to == TicketStatus.Closed && from != TicketStatus.Resolved);
}
