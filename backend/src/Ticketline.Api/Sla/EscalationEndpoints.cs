using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla;

/// <summary>An SLA escalation as its team lead sees it: what happened, on which ticket, and whether they've seen it.</summary>
public sealed record EscalationResponse(
    long Id,
    EscalationKind Kind,
    ClockKind ClockKind,
    DateTimeOffset OccurredAt,
    DateTimeOffset? AcknowledgedAt,
    Priority? PriorityBefore,
    Priority? PriorityAfter,
    EscalationTicket Ticket);

/// <summary>The ticket an escalation is about, with its priority as it is now.</summary>
public sealed record EscalationTicket(int Id, string Reference, string Title, Priority Priority);

public static class EscalationEndpoints
{
    /// <summary>The most a list returns; older escalations are still on their tickets.</summary>
    public const int ListLimit = 100;

    public static void MapEscalationEndpoints(this IEndpointRouteBuilder app)
    {
        var escalations = app.MapGroup("/api/escalations")
            .WithTags("Escalations")
            .RequireAuthorization(Policies.AgentOrAdmin);

        escalations.MapGet("", ListAsync);
        escalations.MapPost("/{id:long}/acknowledge", AcknowledgeAsync);
    }

    /// <summary>The signed-in user's own notifications, newest first. <c>?unacknowledged=true</c> for unread ones only.</summary>
    private static async Task<Ok<List<EscalationResponse>>> ListAsync(
        bool? unacknowledged,
        ClaimsPrincipal principal,
        TicketlineDbContext db)
    {
        var me = principal.GetUserId();
        var mine = db.Escalations.AsNoTracking().Where(e => e.NotifiedUserId == me);
        if (unacknowledged == true)
        {
            mine = mine.Where(e => e.AcknowledgedAt == null);
        }

        var rows = await Project(mine.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(ListLimit))
            .ToListAsync();
        return TypedResults.Ok(rows.Select(ToResponse).ToList());
    }

    /// <summary>Marks an escalation seen. Only the person it was sent to, or an admin, can. Acknowledging twice keeps the first time.</summary>
    private static async Task<Results<Ok<EscalationResponse>, NotFound, ForbidHttpResult>> AcknowledgeAsync(
        long id,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time)
    {
        var escalation = await db.Escalations
            .Where(e => e.Id == id)
            .Select(e => new { e.NotifiedUserId })
            .SingleOrDefaultAsync();
        if (escalation is null)
        {
            return TypedResults.NotFound();
        }

        if (escalation.NotifiedUserId != principal.GetUserId() && !principal.IsInRole(Roles.Admin))
        {
            return TypedResults.Forbid();
        }

        // Conditional, so two clicks at once (or two tabs) can't move the time it was first seen.
        var now = time.GetUtcNow();
        await db.Escalations
            .Where(e => e.Id == id && e.AcknowledgedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.AcknowledgedAt, now));

        var row = await Project(db.Escalations.AsNoTracking().Where(e => e.Id == id)).SingleAsync();
        return TypedResults.Ok(ToResponse(row));
    }

    private static IQueryable<Row> Project(IQueryable<Escalation> escalations) =>
        escalations.Select(e => new Row(
            e.Id, e.TicketId, e.Ticket.Title, e.Ticket.Priority, e.Kind, e.ClockKind,
            e.OccurredAt, e.AcknowledgedAt, e.PriorityBefore, e.PriorityAfter));

    private static EscalationResponse ToResponse(Row row) => new(
        row.Id, row.Kind, row.Clock, row.OccurredAt, row.AcknowledgedAt, row.PriorityBefore, row.PriorityAfter,
        new EscalationTicket(row.TicketId, TicketReference.For(row.TicketId), row.Title, row.Priority));

    private sealed record Row(
        long Id,
        int TicketId,
        string Title,
        Priority Priority,
        EscalationKind Kind,
        ClockKind Clock,
        DateTimeOffset OccurredAt,
        DateTimeOffset? AcknowledgedAt,
        Priority? PriorityBefore,
        Priority? PriorityAfter);
}
