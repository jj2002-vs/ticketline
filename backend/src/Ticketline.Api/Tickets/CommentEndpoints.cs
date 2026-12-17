using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Live;
using Ticketline.Api.Mail.Notifications;
using Ticketline.Api.Errors;
using Ticketline.Api.Sla;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tickets;

public sealed record CreateCommentRequest(string Body, bool IsInternal = false);

public sealed record EditCommentRequest(string Body);

public sealed record CommentResponse(
    long Id,
    PersonRef Author,
    bool FromSupport,
    string? Body,
    bool IsInternal,
    bool IsDeleted,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt,
    bool CanEdit,
    bool CanDelete);

public static class CommentEndpoints
{
    private const int BodyMax = 5000;

    public static void MapCommentEndpoints(this IEndpointRouteBuilder app)
    {
        var comments = app.MapGroup("/api/tickets/{ticketId:int}/comments").WithTags("Comments");

        comments.MapGet("", ListAsync);
        comments.MapPost("", CreateAsync);
        comments.MapPatch("/{commentId:long}", EditAsync);
        comments.MapDelete("/{commentId:long}", DeleteAsync);
    }

    private static async Task<Results<Ok<List<CommentResponse>>, NotFound>> ListAsync(
        int ticketId,
        ClaimsPrincipal principal,
        TicketlineDbContext db)
    {
        var viewer = Viewer.From(principal);
        var ticketStatus = await VisibleTicketStatusAsync(db, ticketId, viewer);
        if (ticketStatus is null)
        {
            return TypedResults.NotFound();
        }

        // Staff never receive internal notes, not even as placeholders.
        var includeInternal = viewer.IsAgent;
        var rows = await db.TicketComments
            .AsNoTracking()
            .Where(c => c.TicketId == ticketId && (includeInternal || !c.IsInternal))
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => new CommentRow(
                c.Id, c.AuthorId, c.Author.DisplayName, c.Body, c.IsInternal, c.CreatedAt, c.EditedAt, c.DeletedAt))
            .ToListAsync();

        var supportAuthors = await SupportAuthorIdsAsync(db, rows.Select(r => r.AuthorId).Distinct().ToList());

        return TypedResults.Ok(rows
            .Select(row => ToResponse(row, supportAuthors.Contains(row.AuthorId), viewer, ticketStatus.Value))
            .ToList());
    }

    private static async Task<Results<Created<CommentResponse>, NotFound, ValidationProblem, ForbidHttpResult>> CreateAsync(
        int ticketId,
        CreateCommentRequest request,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time,
        SlaService sla,
        LiveNotifier live,
        TicketNotifications notifications)
    {
        var viewer = Viewer.From(principal);

        // Tracked, because a staff reply may reopen it.
        var ticket = await db.Tickets.FindAsync(ticketId);
        if (ticket is null || (!viewer.IsAgent && ticket.RequesterId != viewer.Id))
        {
            return TypedResults.NotFound();
        }

        if (request.IsInternal && !viewer.IsAgent)
        {
            return TypedResults.Forbid();
        }

        if (ValidateBody(request.Body) is { } bodyProblem)
        {
            return bodyProblem;
        }

        if (ticket.Status == TicketStatus.Closed)
        {
            return ClosedTicket("Closed tickets can't take new comments. Raise a new ticket instead.");
        }

        var now = time.GetUtcNow();
        var before = LiveTicketState.Of(ticket);
        var comment = TicketComment.Create(ticketId, viewer.Id, request.Body.Trim(), request.IsInternal, now);
        db.TicketComments.Add(comment);

        // One transaction: the comment, any status change and any SLA clock change are saved together.
        await using var transaction = await db.Database.BeginTransactionAsync();
        await ApplyCommentRulesAsync(ticket, viewer, request.IsInternal, now, sla);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.SaveChangesAsync();
                break;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
                // Someone changed the ticket at the same moment (only possible when reopening it). Reload it and
                // its clocks (dropping what we changed on them) and apply the rules again against its current state.
                await db.Entry(ticket).ReloadAsync();
                foreach (var clock in db.ChangeTracker.Entries<SlaClock>().Where(e => e.Entity.TicketId == ticketId).ToList())
                {
                    await clock.ReloadAsync();
                }
                if (ticket.Status == TicketStatus.Closed)
                {
                    db.Entry(comment).State = EntityState.Detached;
                    return ClosedTicket("This ticket was just closed, so it can't take new comments.");
                }
                await ApplyCommentRulesAsync(ticket, viewer, request.IsInternal, now, sla);
            }
        }

        // Queued once the comment is safely saved (after any retry above), in the same transaction.
        await notifications.CommentAddedAsync(ticket, comment, fromSupport: viewer.IsAgent);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        await live.CommentAsync(LiveEventKinds.CommentAdded, ticketId, ticket.RequesterId, request.IsInternal, viewer.Id);
        if (before.ChangesTo(ticket) is { Count: > 0 } reopened)
        {
            await live.TicketAsync(LiveEventKinds.TicketUpdated, ticketId, ticket.RequesterId, viewer.Id, reopened);
        }

        // Read back what was stored (PostgreSQL keeps microseconds), so this response matches later reads.
        return TypedResults.Created(
            $"/api/tickets/{ticketId}/comments/{comment.Id}",
            (await LoadResponseAsync(db, comment.Id, viewer, ticket.Status))!);
    }

    private static async Task<Results<Ok<CommentResponse>, NotFound, ValidationProblem, ForbidHttpResult>> EditAsync(
        int ticketId,
        long commentId,
        EditCommentRequest request,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time,
        LiveNotifier live)
    {
        var viewer = Viewer.From(principal);
        var ticketStatus = await VisibleTicketStatusAsync(db, ticketId, viewer);
        var comment = ticketStatus is null ? null : await FindVisibleCommentAsync(db, ticketId, commentId, viewer);
        if (comment is null)
        {
            return TypedResults.NotFound();
        }

        if (ticketStatus == TicketStatus.Closed)
        {
            return ClosedTicket("Comments on closed tickets can't be changed.");
        }

        if (comment.AuthorId != viewer.Id)
        {
            return TypedResults.Forbid();
        }

        if (comment.IsDeleted)
        {
            return Problems.Field("comment", "This comment has been deleted.");
        }

        if (ValidateBody(request.Body) is { } bodyProblem)
        {
            return bodyProblem;
        }

        comment.Edit(request.Body.Trim(), time.GetUtcNow());
        await db.SaveChangesAsync();
        await PublishAsync(live, db, LiveEventKinds.CommentEdited, comment, viewer.Id);

        return TypedResults.Ok((await LoadResponseAsync(db, comment.Id, viewer, ticketStatus!.Value))!);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ForbidHttpResult>> DeleteAsync(
        int ticketId,
        long commentId,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time,
        LiveNotifier live)
    {
        var viewer = Viewer.From(principal);
        var ticketStatus = await VisibleTicketStatusAsync(db, ticketId, viewer);
        var comment = ticketStatus is null ? null : await FindVisibleCommentAsync(db, ticketId, commentId, viewer);
        if (comment is null)
        {
            return TypedResults.NotFound();
        }

        if (ticketStatus == TicketStatus.Closed)
        {
            return ClosedTicket("Comments on closed tickets can't be changed.");
        }

        // Authors can delete their own comments; admins can remove anyone's.
        if (comment.AuthorId != viewer.Id && !viewer.IsAdmin)
        {
            return TypedResults.Forbid();
        }

        if (comment.IsDeleted)
        {
            return Problems.Field("comment", "This comment has already been deleted.");
        }

        comment.Delete(time.GetUtcNow());
        await db.SaveChangesAsync();
        await PublishAsync(live, db, LiveEventKinds.CommentDeleted, comment, viewer.Id);

        return TypedResults.NoContent();
    }

    /// <summary>
    /// What a new comment does to the ticket and its SLA clocks:
    /// <list type="bullet">
    /// <item>A reply from IT that the requester can see meets the first-response clock (internal notes never do).</item>
    /// <item>A staff reply is what the agent was waiting for, so a Pending ticket goes back to Open and its resolution clock resumes.</item>
    /// </list>
    /// </summary>
    private static async Task ApplyCommentRulesAsync(
        Ticket ticket, Viewer viewer, bool isInternal, DateTimeOffset now, SlaService sla)
    {
        if (viewer.IsAgent && !isInternal)
        {
            await sla.OnPublicAgentReplyAsync(ticket, now);
        }

        if (!viewer.IsAgent && ticket.Status == TicketStatus.Pending)
        {
            await sla.MoveAsync(ticket, TicketStatus.Open, resolution: null, now);
        }
    }

    /// <summary>The ticket's status if the viewer may see it; null if it doesn't exist or isn't theirs.</summary>
    private static async Task<TicketStatus?> VisibleTicketStatusAsync(TicketlineDbContext db, int ticketId, Viewer viewer)
    {
        var ticket = await db.Tickets
            .AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.RequesterId, t.Status })
            .SingleOrDefaultAsync();

        return ticket is not null && (viewer.IsAgent || ticket.RequesterId == viewer.Id)
            ? ticket.Status
            : null;
    }

    /// <summary>Tracked comment, or null if missing, on another ticket, or an internal note the viewer can't see.</summary>
    private static async Task<TicketComment?> FindVisibleCommentAsync(
        TicketlineDbContext db, int ticketId, long commentId, Viewer viewer)
    {
        var comment = await db.TicketComments.SingleOrDefaultAsync(c => c.Id == commentId && c.TicketId == ticketId);
        return comment is null || (comment.IsInternal && !viewer.IsAgent) ? null : comment;
    }

    private static async Task<CommentResponse?> LoadResponseAsync(
        TicketlineDbContext db, long commentId, Viewer viewer, TicketStatus ticketStatus)
    {
        var row = await db.TicketComments
            .AsNoTracking()
            .Where(c => c.Id == commentId)
            .Select(c => new CommentRow(
                c.Id, c.AuthorId, c.Author.DisplayName, c.Body, c.IsInternal, c.CreatedAt, c.EditedAt, c.DeletedAt))
            .SingleOrDefaultAsync();
        if (row is null)
        {
            return null;
        }

        var fromSupport = (await SupportAuthorIdsAsync(db, [row.AuthorId])).Contains(row.AuthorId);
        return ToResponse(row, fromSupport, viewer, ticketStatus);
    }

    private static async Task<HashSet<Guid>> SupportAuthorIdsAsync(TicketlineDbContext db, List<Guid> authorIds)
    {
        if (authorIds.Count == 0)
        {
            return [];
        }

        var ids = await UserEndpoints.AssignableUsers(db)
            .Where(u => authorIds.Contains(u.Id))
            .Select(u => u.Id)
            .ToListAsync();

        // Notes written by the SLA sweep come from support, even though the system user has no role.
        HashSet<Guid> support = [.. ids];
        if (authorIds.Contains(SystemUser.Id))
        {
            support.Add(SystemUser.Id);
        }

        return support;
    }

    private static CommentResponse ToResponse(CommentRow row, bool fromSupport, Viewer viewer, TicketStatus ticketStatus)
    {
        var deleted = row.DeletedAt is not null;
        var changeable = !deleted && ticketStatus != TicketStatus.Closed;
        var isAuthor = row.AuthorId == viewer.Id;

        return new CommentResponse(
            row.Id,
            new PersonRef(row.AuthorId, row.AuthorName),
            fromSupport,
            row.Body,
            row.IsInternal,
            deleted,
            row.CreatedAt,
            row.EditedAt,
            CanEdit: changeable && isAuthor,
            CanDelete: changeable && (isAuthor || viewer.IsAdmin));
    }

    private static ValidationProblem? ValidateBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return Problems.Field("body", "Write a message first.");
        }

        return TextRules.Problem(body, BodyMax) is { } problem ? Problems.Field("body", problem) : null;
    }

    private static ValidationProblem ClosedTicket(string message) => Problems.Field("ticket", message);

    /// <summary>Tells open browsers a comment changed (internal notes reach agents only). Call after saving.</summary>
    private static async Task PublishAsync(LiveNotifier live, TicketlineDbContext db, string kind, TicketComment comment, Guid actorId)
    {
        var requesterId = await db.Tickets.Where(t => t.Id == comment.TicketId).Select(t => t.RequesterId).SingleAsync();
        await live.CommentAsync(kind, comment.TicketId, requesterId, comment.IsInternal, actorId);
    }

    private sealed record CommentRow(
        long Id,
        Guid AuthorId,
        string AuthorName,
        string? Body,
        bool IsInternal,
        DateTimeOffset CreatedAt,
        DateTimeOffset? EditedAt,
        DateTimeOffset? DeletedAt);

    private readonly record struct Viewer(Guid Id, bool IsAgent, bool IsAdmin)
    {
        public static Viewer From(ClaimsPrincipal principal) =>
            new(principal.GetUserId(), principal.IsAgentOrAdmin(), principal.IsInRole(Roles.Admin));
    }
}
