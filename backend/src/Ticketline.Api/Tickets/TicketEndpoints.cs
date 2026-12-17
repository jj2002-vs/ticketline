using System.Linq.Expressions;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Mail.Notifications;
using Ticketline.Api.Errors;
using Ticketline.Api.Live;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tickets;

/// <param name="Status">Status names, repeated (<c>status=New&amp;status=Open</c>) or comma-separated (<c>status=New,Open</c>).</param>
/// <param name="Priority">Priority names, repeated or comma-separated like <paramref name="Status"/>.</param>
public sealed record TicketQuery(
    string[]? Status,
    string[]? Priority,
    int? CategoryId,
    int? TeamId,
    string? Assignee,
    string? Search,
    string? Sort,
    string? Sla,
    int? Page,
    int? PageSize);

public static class TicketEndpoints
{
    private const int TitleMax = 200, DescriptionMax = 5000, ShortTextMax = 100, ResolutionMax = 2000;
    private const int MaxPage = 10_000, MaxPageSize = 100;
    private const string WithdrawnResolution = "Withdrawn by the requester.";
    private static readonly string[] SortOptions = ["newest", "oldest", "priority", "updated", "due"];
    private static readonly string[] SlaFilters = ["atRisk", "breached", "dueToday"];
    private static readonly TimeZoneInfo DeskTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static void MapTicketEndpoints(this IEndpointRouteBuilder app)
    {
        var tickets = app.MapGroup("/api/tickets").WithTags("Tickets");

        tickets.MapPost("", CreateAsync);
        tickets.MapGet("", ListAsync);
        tickets.MapGet("/{id:int}", GetAsync);
        tickets.MapPatch("/{id:int}", UpdateAsync).RequireAuthorization(Policies.AgentOrAdmin);
        tickets.MapPost("/{id:int}/assign", AssignAsync).RequireAuthorization(Policies.AgentOrAdmin);
        tickets.MapPost("/{id:int}/status", ChangeStatusAsync);

        app.MapGet("/api/categories", ListCategoriesAsync).WithTags("Tickets");
    }

    private static async Task<Results<Created<TicketDetail>, ValidationProblem, ForbidHttpResult>> CreateAsync(
        CreateTicketRequest request,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time,
        IConfiguration configuration,
        SlaService sla,
        LiveNotifier live,
        TicketNotifications notifications,
        CancellationToken cancellationToken)
    {
        var isAgent = principal.IsAgentOrAdmin();

        // Only agents assess impact or log tickets on someone else's behalf (e.g. from a phone call).
        if (!isAgent && (request.Impact is not null || request.RequesterId is not null))
        {
            return TypedResults.Forbid();
        }

        var errors = new ValidationErrors();
        errors.Text("title", request.Title, TitleMax, required: true);
        errors.Text("description", request.Description, DescriptionMax, required: true);
        errors.Text("affectedDevice", request.AffectedDevice, ShortTextMax);
        errors.Text("location", request.Location, ShortTextMax);
        errors.Enum("urgency", request.Urgency);
        if (request.Impact is { } impact) errors.Enum("impact", impact);
        if (!await db.Categories.AnyAsync(c => c.Id == request.CategoryId && c.IsActive))
        {
            errors.Add("categoryId", "Choose a category from the list.");
        }

        var requesterId = request.RequesterId ?? principal.GetUserId();
        var requester = await db.Users.FindAsync(requesterId);
        if (requester is null)
        {
            errors.Add("requesterId", "That person doesn't have an account.");
        }

        if (errors.Any)
        {
            return errors.ToProblem();
        }

        var now = time.GetUtcNow();
        var ticket = new Ticket
        {
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            CategoryId = request.CategoryId,
            AffectedDevice = Clean(request.AffectedDevice),
            Location = Clean(request.Location),
            Department = requester!.Department,
            RequesterId = requesterId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        // Impact starts Low until an agent has assessed how many people are affected.
        ticket.SetPriorityInputs(request.Impact ?? Impact.Low, request.Urgency);

        // Routing and the insert share one transaction, so the round-robin member rows stay
        // locked until the ticket exists and two creations can't pick the same person.
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var autoAssign = configuration.GetValue("Tickets:AutoAssign", defaultValue: true);
            await AssignmentService.AssignOnCreateAsync(db, ticket, autoAssign, time, cancellationToken);
            db.Tickets.Add(ticket);
            // Both SLA clocks start now, on the calendar of the team routing just picked, and save with the ticket.
            await sla.OnCreatedAsync(ticket, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            // Emails need the ticket's number, so they're queued after the insert, still inside the transaction.
            await notifications.TicketCreatedAsync(ticket, principal.GetUserId(), cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await live.TicketAsync(LiveEventKinds.TicketCreated, ticket.Id, ticket.RequesterId, principal.GetUserId(), ct: cancellationToken);
        return TypedResults.Created($"/api/tickets/{ticket.Id}", await LoadDetailAsync(db, ticket.Id, now, isAgent));
    }

    private static async Task<Results<Ok<PagedResult<TicketSummary>>, ValidationProblem>> ListAsync(
        [AsParameters] TicketQuery query,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time)
    {
        var userId = principal.GetUserId();
        var isAgent = principal.IsAgentOrAdmin();
        var now = time.GetUtcNow();

        if (TryParseList(query, isAgent, out var list) is { } problem)
        {
            return problem;
        }

        var tickets = Filter(db.Tickets.AsNoTracking(), list, userId, isAgent, db, now);
        var total = await tickets.CountAsync();

        // Activity = the ticket changing or a new comment. Comments are kept off the ticket row (so they never
        // cause edit conflicts), so the newest one is looked up here. Staff can't see internal notes, so those
        // don't count as activity in their lists either.
        var rows = tickets.Select(t => new ListRow
        {
            Ticket = t,
            LastComment = db.TicketComments
                .Where(c => c.TicketId == t.Id && (isAgent || !c.IsInternal))
                .Max(c => (DateTimeOffset?)c.CreatedAt),
        });

        var items = await Order(rows, list.Sort, db, now)
            .Skip((list.Page - 1) * list.PageSize)
            .Take(list.PageSize)
            .Select(r => new TicketSummary(
                r.Ticket.Id,
                r.Ticket.Title,
                r.Ticket.Status,
                r.Ticket.Priority,
                r.Ticket.Category.Name,
                r.Ticket.Team == null ? null : new TeamRef(r.Ticket.Team.Id, r.Ticket.Team.Name),
                new PersonRef(r.Ticket.Requester.Id, r.Ticket.Requester.DisplayName),
                r.Ticket.Assignee == null ? null : new PersonRef(r.Ticket.Assignee.Id, r.Ticket.Assignee.DisplayName),
                r.Ticket.CreatedAt,
                r.Ticket.UpdatedAt,
                r.LastComment != null && r.LastComment > r.Ticket.UpdatedAt ? r.LastComment.Value : r.Ticket.UpdatedAt))
            .ToListAsync();

        var clocks = await ClocksForAsync(db, items.Select(i => i.Id).ToList());
        var withSla = items
            .Select(i => i with { Sla = SlaViews.For(clocks[i.Id], i.Status, now, isAgent) })
            .ToList();

        return TypedResults.Ok(new PagedResult<TicketSummary>(withSla, list.Page, list.PageSize, total));
    }

    /// <summary>Who a list is filtered to, from <c>assignee=</c>.</summary>
    private enum AssigneeFilter
    {
        Anyone,
        Me,
        Unassigned,
        Person,
    }

    /// <summary>A ticket list request once its query string has been checked.</summary>
    private sealed record TicketListRequest(
        TicketStatus[] Statuses,
        Priority[] Priorities,
        int? CategoryId,
        int? TeamId,
        AssigneeFilter Assignee,
        Guid? AssigneeId,
        string? Search,
        string? SlaFilter,
        string Sort,
        int Page,
        int PageSize);

    /// <summary>A ticket with its newest comment time visible to the caller, for sorting by activity.</summary>
    private sealed class ListRow
    {
        public required Ticket Ticket { get; init; }

        public DateTimeOffset? LastComment { get; init; }
    }

    /// <summary>Checks a list query and normalises it. Returns the first problem found, or null.</summary>
    private static ValidationProblem? TryParseList(TicketQuery query, bool isAgent, out TicketListRequest list)
    {
        list = null!;

        if (!QueryLists.TryParse<TicketStatus>(query.Status, out var statuses))
        {
            return Problems.Field("status", $"Use one or more of: {QueryLists.Names<TicketStatus>()}.");
        }

        if (!QueryLists.TryParse<Priority>(query.Priority, out var priorities))
        {
            return Problems.Field("priority", $"Use one or more of: {QueryLists.Names<Priority>()}.");
        }

        AssigneeFilter assignee;
        Guid? assigneeId = null;
        switch (query.Assignee?.Trim().ToLowerInvariant())
        {
            case null or "":
                assignee = AssigneeFilter.Anyone;
                break;
            case "me":
                assignee = AssigneeFilter.Me;
                break;
            case "unassigned":
                assignee = AssigneeFilter.Unassigned;
                break;
            case var value when Guid.TryParse(value, out var id):
                assignee = AssigneeFilter.Person;
                assigneeId = id;
                break;
            default:
                return Problems.Field("assignee", "Use \"me\", \"unassigned\" or a user ID.");
        }

        string? slaFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Sla))
        {
            slaFilter = SlaFilters.FirstOrDefault(f => string.Equals(f, query.Sla.Trim(), StringComparison.OrdinalIgnoreCase));
            if (!isAgent || slaFilter is null)
            {
                return Problems.Field("sla", isAgent
                    ? $"Filter by one of: {string.Join(", ", SlaFilters)}."
                    : "Only IT staff can filter by SLA.");
            }
        }

        var sort = query.Sort?.Trim().ToLowerInvariant() ?? "newest";
        if (!SortOptions.Contains(sort))
        {
            return Problems.Field("sort", $"Sort by one of: {string.Join(", ", SortOptions)}.");
        }

        // Like the SLA filters: the order would hint which of their tickets have missed a target.
        if (sort == "due" && !isAgent)
        {
            return Problems.Field("sort", "Only IT staff can sort by due time.");
        }

        if (query.Page is < 1 or > MaxPage)
        {
            return Problems.Field("page", $"Pages run from 1 to {MaxPage}.");
        }

        list = new TicketListRequest(
            statuses,
            priorities,
            query.CategoryId,
            query.TeamId,
            assignee,
            assigneeId,
            string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
            slaFilter,
            sort,
            query.Page ?? 1,
            Math.Clamp(query.PageSize ?? 25, 1, MaxPageSize));
        return null;
    }

    private static IQueryable<Ticket> Filter(
        IQueryable<Ticket> tickets, TicketListRequest list, Guid userId, bool isAgent, TicketlineDbContext db, DateTimeOffset now)
    {
        // Staff only ever see tickets they raised, whatever filters they send.
        if (!isAgent)
        {
            tickets = tickets.Where(t => t.RequesterId == userId);
        }

        if (list.Statuses.Length > 0)
        {
            var statuses = list.Statuses;
            tickets = tickets.Where(t => statuses.Contains(t.Status));
        }

        if (list.Priorities.Length > 0)
        {
            var priorities = list.Priorities;
            tickets = tickets.Where(t => priorities.Contains(t.Priority));
        }

        if (list.CategoryId is { } categoryId)
        {
            tickets = tickets.Where(t => t.CategoryId == categoryId);
        }

        if (list.TeamId is { } teamId)
        {
            tickets = tickets.Where(t => t.TeamId == teamId);
        }

        var assigneeId = list.AssigneeId;
        tickets = list.Assignee switch
        {
            AssigneeFilter.Me => tickets.Where(t => t.AssigneeId == userId),
            AssigneeFilter.Unassigned => tickets.Where(t => t.AssigneeId == null),
            AssigneeFilter.Person => tickets.Where(t => t.AssigneeId == assigneeId),
            _ => tickets,
        };

        if (list.Search is { } term)
        {
            var pattern = $"%{EscapeLike(term)}%";
            var number = term.StartsWith(TicketReference.Prefix, StringComparison.OrdinalIgnoreCase)
                ? term[TicketReference.Prefix.Length..]
                : term;

            tickets = int.TryParse(number, out var id)
                ? tickets.Where(t => t.Id == id || EF.Functions.ILike(t.Title, pattern, @"\"))
                : tickets.Where(t => EF.Functions.ILike(t.Title, pattern, @"\"));
        }

        return list.SlaFilter is { } filter ? FilterBySla(tickets, db, filter, now) : tickets;
    }

    /// <summary>Every order ends on the ID, so paging is stable when other values tie.</summary>
    private static IOrderedQueryable<ListRow> Order(IQueryable<ListRow> rows, string sort, TicketlineDbContext db, DateTimeOffset now) =>
        sort switch
        {
            "oldest" => rows.OrderBy(r => r.Ticket.CreatedAt).ThenBy(r => r.Ticket.Id),
            "priority" => rows.OrderBy(r => r.Ticket.Priority).ThenBy(r => r.Ticket.CreatedAt).ThenBy(r => r.Ticket.Id),
            "updated" => rows
                .OrderByDescending(r => r.LastComment > r.Ticket.UpdatedAt ? r.LastComment : r.Ticket.UpdatedAt)
                .ThenByDescending(r => r.Ticket.Id),
            "due" => OrderByDue(rows, db, now),
            _ => rows.OrderByDescending(r => r.Ticket.CreatedAt).ThenByDescending(r => r.Ticket.Id),
        };

    /// <summary>
    /// Most urgent first: open tickets whose resolution clock has breached, then running resolution clocks by due
    /// time (so at-risk ones come next), then everything with no running clock (paused, met, closed).
    /// </summary>
    private static IOrderedQueryable<ListRow> OrderByDue(IQueryable<ListRow> rows, TicketlineDbContext db, DateTimeOffset now)
    {
        var breachedClock = IsBreached(now);
        return rows
            .OrderBy(r => TicketWorkflow.ActiveStatuses.Contains(r.Ticket.Status) && db.SlaClocks
                    .Where(c => c.TicketId == r.Ticket.Id && c.Kind == ClockKind.Resolution)
                    .Any(breachedClock)
                ? 0
                : TicketWorkflow.ActiveStatuses.Contains(r.Ticket.Status) && db.SlaClocks.Any(c =>
                    c.TicketId == r.Ticket.Id && c.Kind == ClockKind.Resolution && c.MetAt == null && c.RunningSince != null)
                    ? 1
                    : 2)
            .ThenBy(r => db.SlaClocks
                .Where(c => c.TicketId == r.Ticket.Id && c.Kind == ClockKind.Resolution && c.MetAt == null && c.RunningSince != null)
                .Select(c => c.DueAt)
                .FirstOrDefault())
            .ThenBy(r => r.Ticket.Id);
    }

    /// <summary>An unmet clock that has breached: stamped by the sweep, or past due and still counting.</summary>
    private static Expression<Func<SlaClock, bool>> IsBreached(DateTimeOffset now) =>
        c => c.MetAt == null && (c.BreachedAt != null || (c.RunningSince != null && c.DueAt <= now));

    private static async Task<Results<Ok<TicketDetail>, NotFound>> GetAsync(
        int id,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time)
    {
        var detail = await LoadDetailAsync(db, id, time.GetUtcNow(), principal.IsAgentOrAdmin());

        // Someone else's ticket is a 404, not a 403, so staff can't probe which ticket numbers exist.
        return detail is not null && CanSee(principal, detail.Requester.Id)
            ? TypedResults.Ok(detail)
            : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<TicketDetail>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        int id,
        UpdateTicketRequest request,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time,
        SlaService sla,
        LiveNotifier live)
    {
        var ticket = await db.Tickets.FindAsync(id);
        if (ticket is null)
        {
            return TypedResults.NotFound();
        }

        if (ticket.Status == TicketStatus.Closed)
        {
            return Problems.Field("status", "Closed tickets can't be edited.");
        }

        var errors = new ValidationErrors();
        if (request.Title is not null) errors.Text("title", request.Title, TitleMax, required: true);
        if (request.Description is not null) errors.Text("description", request.Description, DescriptionMax, required: true);
        errors.Text("affectedDevice", request.AffectedDevice, ShortTextMax);
        errors.Text("location", request.Location, ShortTextMax);
        if (request.Impact is { } impact) errors.Enum("impact", impact);
        if (request.Urgency is { } urgency) errors.Enum("urgency", urgency);
        if (request.CategoryId is { } categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId && c.IsActive))
        {
            errors.Add("categoryId", "Choose a category from the list.");
        }
        var changesTeam = request.TeamId is { } teamId && teamId != ticket.TeamId;
        if (changesTeam && !await db.Teams.AnyAsync(t => t.Id == request.TeamId && t.IsActive))
        {
            errors.Add("teamId", "Choose an active team.");
        }
        if (errors.Any)
        {
            return errors.ToProblem();
        }

        var now = time.GetUtcNow();
        var previousTeam = ticket.TeamId;
        var previousPriority = ticket.Priority;
        var before = LiveTicketState.Of(ticket);
        var detailsChanged = request.Title is not null || request.Description is not null || request.CategoryId is not null
            || request.AffectedDevice is not null || request.Location is not null;
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (changesTeam)
        {
            var newTeam = request.TeamId!.Value;
            // The assignee comes along only if they work in the new team; otherwise the
            // ticket lands unassigned in that team's queue.
            if (ticket.AssigneeId is { } assignee
                && !await db.TeamMembers.AnyAsync(m => m.TeamId == newTeam && m.UserId == assignee && m.IsActive))
            {
                ticket.AssignTo(null, now);
            }
            ticket.SetTeam(newTeam);
        }

        if (request.Title is not null) ticket.Title = request.Title.Trim();
        if (request.Description is not null) ticket.Description = request.Description.Trim();
        if (request.CategoryId is { } newCategory) ticket.CategoryId = newCategory;
        if (request.AffectedDevice is not null) ticket.AffectedDevice = Clean(request.AffectedDevice);
        if (request.Location is not null) ticket.Location = Clean(request.Location);
        if (request.Impact is not null || request.Urgency is not null)
        {
            ticket.SetPriorityInputs(request.Impact ?? ticket.Impact, request.Urgency ?? ticket.Urgency);
        }
        ticket.UpdatedAt = now;

        // Team first (re-plan running clocks on the new team's hours), then priority (swap targets on those hours).
        if (changesTeam)
        {
            await sla.OnTeamChangedAsync(ticket, previousTeam, now);
        }
        if (ticket.Priority != previousPriority)
        {
            await sla.OnPriorityChangedAsync(ticket, now);
        }

        if (!await TrySaveAsync(db, ticket, request.Version))
        {
            return EditConflict();
        }

        await live.TicketAsync(LiveEventKinds.TicketUpdated, id, ticket.RequesterId, principal.GetUserId(), before.ChangesTo(ticket, detailsChanged));
        return TypedResults.Ok((await LoadDetailAsync(db, id, now, isAgent: true))!);
    }

    private static async Task<Results<Ok<TicketDetail>, NotFound, ValidationProblem, ProblemHttpResult>> AssignAsync(
        int id,
        AssignTicketRequest request,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time,
        SlaService sla,
        LiveNotifier live,
        TicketNotifications notifications)
    {
        var ticket = await db.Tickets.FindAsync(id);
        if (ticket is null)
        {
            return TypedResults.NotFound();
        }

        if (ticket.Status == TicketStatus.Closed)
        {
            return Problems.Field("status", "Closed tickets can't be reassigned.");
        }

        if (request.AssigneeId is { } assigneeId
            && !await UserEndpoints.AssignableUsers(db).AnyAsync(u => u.Id == assigneeId))
        {
            return Problems.Field("assigneeId", "Tickets can only be assigned to agents or admins.");
        }

        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var previousStatus = ticket.Status;
        var before = LiveTicketState.Of(ticket);
        var previousAssignee = ticket.AssigneeId;
        ticket.AssignTo(request.AssigneeId, now);
        await sla.OnStatusChangedAsync(ticket, previousStatus, ticket.Status, now); // picking up New → Open: no SLA change today
        await notifications.AssignedAsync(ticket, previousAssignee, principal.GetUserId());

        if (!await TrySaveAsync(db, ticket, request.Version))
        {
            return EditConflict();
        }

        await live.TicketAsync(LiveEventKinds.TicketUpdated, id, ticket.RequesterId, principal.GetUserId(), before.ChangesTo(ticket));
        return TypedResults.Ok((await LoadDetailAsync(db, id, now, isAgent: true))!);
    }

    private static async Task<Results<Ok<TicketDetail>, NotFound, ValidationProblem, ForbidHttpResult, ProblemHttpResult>> ChangeStatusAsync(
        int id,
        ChangeStatusRequest request,
        ClaimsPrincipal principal,
        TicketlineDbContext db,
        TimeProvider time,
        SlaService sla,
        LiveNotifier live,
        TicketNotifications notifications)
    {
        var ticket = await db.Tickets.FindAsync(id);
        if (ticket is null || !CanSee(principal, ticket.RequesterId))
        {
            return TypedResults.NotFound();
        }

        var isAgent = principal.IsAgentOrAdmin();

        // The resolution is IT's record of the fix, so only agents write it. Text staff send is ignored:
        // confirming a fix keeps the agent's note, and a withdrawal gets the standard note below.
        var resolution = isAgent ? Clean(request.Resolution) : null;
        if (resolution is not null)
        {
            var errors = new ValidationErrors();
            errors.Text("resolution", resolution, ResolutionMax);
            if (errors.Any)
            {
                return errors.ToProblem();
            }
        }

        switch (TicketWorkflow.Check(ticket.Status, request.Status, isAgent, resolution))
        {
            case StatusChangeError.NotAllowedFromCurrentStatus:
                return Problems.Field("status", $"A {ticket.Status} ticket can't be moved to {request.Status}.");
            case StatusChangeError.NotAllowedForRole:
                return TypedResults.Forbid();
            case StatusChangeError.ResolutionRequired:
                return Problems.Field("resolution", "Add a note saying how this was resolved, or why it's being closed.");
        }

        if (!isAgent && request.Status == TicketStatus.Closed && ticket.Status != TicketStatus.Resolved)
        {
            resolution = WithdrawnResolution;
        }

        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var before = LiveTicketState.Of(ticket);
        var previousStatus = ticket.Status;
        await sla.MoveAsync(ticket, request.Status, resolution, now);
        await notifications.StatusChangedAsync(ticket, previousStatus, principal.GetUserId());

        if (!await TrySaveAsync(db, ticket, request.Version))
        {
            return EditConflict();
        }

        await live.TicketAsync(LiveEventKinds.TicketUpdated, id, ticket.RequesterId, principal.GetUserId(), before.ChangesTo(ticket));
        return TypedResults.Ok((await LoadDetailAsync(db, id, now, isAgent))!);
    }

    private static async Task<Ok<List<CategoryResponse>>> ListCategoriesAsync(TicketlineDbContext db) =>
        TypedResults.Ok(await db.Categories
            .AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Id)
            .Select(c => new CategoryResponse(c.Id, c.Name))
            .ToListAsync());

    private static bool CanSee(ClaimsPrincipal principal, Guid requesterId) =>
        principal.IsAgentOrAdmin() || principal.GetUserId() == requesterId;

    /// <summary>
    /// Saves only if nobody else has changed the ticket since the caller loaded it.
    /// The caller sends the version it saw; PostgreSQL's xmin tells us if it's still current.
    /// Commits the caller's transaction (ticket and SLA clock changes together) when it succeeds.
    /// </summary>
    private static async Task<bool> TrySaveAsync(TicketlineDbContext db, Ticket ticket, uint expectedVersion)
    {
        db.Entry(ticket).Property(t => t.Version).OriginalValue = expectedVersion;
        try
        {
            await db.SaveChangesAsync();
            if (db.Database.CurrentTransaction is { } transaction)
            {
                await transaction.CommitAsync();
            }
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private static ProblemHttpResult EditConflict() => TypedResults.Problem(
        title: "Ticket changed",
        detail: "Someone else updated this ticket while you were editing it. Reload it and try again.",
        statusCode: StatusCodes.Status409Conflict);

    private static async Task<TicketDetail?> LoadDetailAsync(TicketlineDbContext db, int id, DateTimeOffset now, bool isAgent)
    {
        var detail = await db.Tickets
            .AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new TicketDetail(
                t.Id,
                t.Title,
                t.Description,
                t.Status,
                t.Impact,
                t.Urgency,
                t.Priority,
                new CategoryResponse(t.Category.Id, t.Category.Name),
                t.Team == null ? null : new TeamRef(t.Team.Id, t.Team.Name),
                t.AffectedDevice,
                t.Department,
                t.Location,
                new PersonRef(t.Requester.Id, t.Requester.DisplayName),
                t.Assignee == null ? null : new PersonRef(t.Assignee.Id, t.Assignee.DisplayName),
                t.Resolution,
                t.CreatedAt,
                t.UpdatedAt,
                t.ResolvedAt,
                t.ClosedAt,
                t.Version))
            .SingleOrDefaultAsync();
        if (detail is null)
        {
            return null;
        }

        var clocks = await ClocksForAsync(db, [id]);
        return detail with { Sla = SlaViews.For(clocks[id], detail.Status, now, isAgent) };
    }

    /// <summary>The SLA clocks of these tickets, grouped by ticket (an empty group for a ticket without clocks).</summary>
    private static async Task<ILookup<int, SlaClock>> ClocksForAsync(TicketlineDbContext db, List<int> ticketIds) =>
        ticketIds.Count == 0
            ? Array.Empty<SlaClock>().ToLookup(c => c.TicketId)
            : (await db.SlaClocks.AsNoTracking().Where(c => ticketIds.Contains(c.TicketId)).ToListAsync())
                .ToLookup(c => c.TicketId);

    /// <summary>
    /// Agents' SLA views of the queue. Only tickets still being worked on (New, Open, Pending) count.
    /// <list type="bullet">
    /// <item><c>breached</c>: a clock passed its due time without being met.</item>
    /// <item><c>atRisk</c>: a running clock passed its at-risk point, and nothing has breached yet (so the two views never overlap).</item>
    /// <item><c>dueToday</c>: the resolution clock is running and falls due between now and midnight UK time
    /// (one that's already overdue is in <c>breached</c> instead).</item>
    /// </list>
    /// </summary>
    private static IQueryable<Ticket> FilterBySla(IQueryable<Ticket> tickets, TicketlineDbContext db, string filter, DateTimeOffset now)
    {
        var breachedClock = IsBreached(now);
        var active = tickets.Where(t => TicketWorkflow.ActiveStatuses.Contains(t.Status));
        var breached = active.Where(t => db.SlaClocks.Where(c => c.TicketId == t.Id).Any(breachedClock));

        switch (filter)
        {
            case "breached":
                return breached;

            case "atRisk":
                return active
                    .Where(t => db.SlaClocks.Any(c => c.TicketId == t.Id && c.MetAt == null && c.BreachedAt == null
                        && c.RunningSince != null && c.AtRiskAt <= now && c.DueAt > now))
                    .Where(t => !db.SlaClocks.Where(c => c.TicketId == t.Id).Any(breachedClock));

            default: // dueToday
                var localNow = TimeZoneInfo.ConvertTime(now, DeskTimeZone);
                var midnight = TimeZoneInfo.ConvertTimeToUtc(localNow.Date.AddDays(1), DeskTimeZone);
                var endOfDay = new DateTimeOffset(midnight, TimeSpan.Zero);
                return active.Where(t => db.SlaClocks.Any(c => c.TicketId == t.Id && c.Kind == ClockKind.Resolution
                    && c.MetAt == null && c.BreachedAt == null
                    && c.RunningSince != null && c.DueAt > now && c.DueAt < endOfDay));
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private sealed class ValidationErrors
    {
        private readonly Dictionary<string, string[]> _errors = [];

        public bool Any => _errors.Count > 0;

        public void Add(string field, string message) => _errors[field] = [message];

        public void Text(string field, string? value, int maxLength, bool required = false)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (required) Add(field, TextRules.RequiredMessage);
            }
            else if (TextRules.Problem(value, maxLength) is { } problem)
            {
                Add(field, problem);
            }
        }

        public void Enum<TEnum>(string field, TEnum value) where TEnum : struct, Enum
        {
            if (!System.Enum.IsDefined(value))
            {
                Add(field, $"Choose one of: {string.Join(", ", System.Enum.GetNames<TEnum>())}.");
            }
        }

        public ValidationProblem ToProblem() => TypedResults.ValidationProblem(_errors);
    }
}
