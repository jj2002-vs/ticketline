using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Live;

/// <summary>
/// Builds and publishes live events for the code that changes tickets. Call it only after the change has
/// committed, so a rolled-back or refused change never reaches a browser.
/// </summary>
public sealed class LiveNotifier(ILiveEvents bus, TicketlineDbContext db, IMemoryCache cache, TimeProvider time)
{
    private static readonly TimeSpan NameCacheFor = TimeSpan.FromMinutes(10);

    /// <summary>A ticket was raised, changed or closed. Its requester and agents receive it.</summary>
    public async Task TicketAsync(
        string kind, int ticketId, Guid requesterId, Guid? actorId, IReadOnlyList<string>? fields = null, CancellationToken ct = default)
    {
        bus.Publish(new LiveEvent(kind, LiveAudience.TicketParticipants, time.GetUtcNow())
        {
            TicketId = ticketId,
            RequesterId = requesterId,
            ActorId = actorId,
            ActorName = await NameOfAsync(actorId, ct),
            Fields = fields is { Count: > 0 } ? fields : null,
        });
    }

    /// <summary>A comment was added, edited or deleted. Internal notes reach agents only.</summary>
    public async Task CommentAsync(
        string kind, int ticketId, Guid requesterId, bool isInternal, Guid actorId, CancellationToken ct = default)
    {
        bus.Publish(new LiveEvent(kind, isInternal ? LiveAudience.Agents : LiveAudience.TicketParticipants, time.GetUtcNow())
        {
            TicketId = ticketId,
            RequesterId = requesterId,
            ActorId = actorId,
            ActorName = await NameOfAsync(actorId, ct),
        });
    }

    /// <summary>A ticket's SLA state changed outside a ticket edit (the sweep). Agents only: staff never see SLA detail.</summary>
    public void SlaChanged(int ticketId) =>
        bus.Publish(new LiveEvent(LiveEventKinds.SlaChanged, LiveAudience.Agents, time.GetUtcNow())
        {
            TicketId = ticketId,
            ActorId = SystemUser.Id,
            ActorName = SystemUser.DisplayName,
        });

    /// <summary>A new escalation for <paramref name="recipientId"/>. Nobody else receives it.</summary>
    public void EscalationCreated(int ticketId, Guid recipientId) =>
        bus.Publish(new LiveEvent(LiveEventKinds.EscalationCreated, LiveAudience.Recipient, time.GetUtcNow())
        {
            TicketId = ticketId,
            RecipientId = recipientId,
            ActorId = SystemUser.Id,
            ActorName = SystemUser.DisplayName,
        });

    private async Task<string?> NameOfAsync(Guid? userId, CancellationToken ct)
    {
        if (userId is not { } id)
        {
            return null;
        }

        if (id == SystemUser.Id)
        {
            return SystemUser.DisplayName;
        }

        return await cache.GetOrCreateAsync(("live-actor-name", id), entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = NameCacheFor;
            return db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.DisplayName).SingleOrDefaultAsync(ct);
        });
    }
}

/// <summary>The parts of a ticket that ticket.updated reports on, captured before a change to compare with after it.</summary>
public readonly record struct LiveTicketState(TicketStatus Status, Priority Priority, Guid? AssigneeId, int? TeamId)
{
    public static LiveTicketState Of(Ticket ticket) => new(ticket.Status, ticket.Priority, ticket.AssigneeId, ticket.TeamId);

    /// <summary>Which fields differ in <paramref name="after"/>, plus "details" when other fields were edited.</summary>
    public IReadOnlyList<string> ChangesTo(Ticket after, bool detailsChanged = false)
    {
        var fields = new List<string>(5);
        if (after.Status != Status) fields.Add(LiveTicketFields.Status);
        if (after.Priority != Priority) fields.Add(LiveTicketFields.Priority);
        if (after.AssigneeId != AssigneeId) fields.Add(LiveTicketFields.Assignee);
        if (after.TeamId != TeamId) fields.Add(LiveTicketFields.Team);
        if (detailsChanged) fields.Add(LiveTicketFields.Details);
        return fields;
    }
}
