using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Teams;

public sealed record CalendarRef(int Id, string Name);

public sealed record TeamMemberResponse(Guid Id, string DisplayName, bool IsActive, DateTimeOffset? LastAssignedAt);

/// <summary>A team with everyone who has ever been in it (former members have IsActive false).</summary>
public sealed record TeamResponse(
    int Id,
    string Name,
    bool IsActive,
    CalendarRef Calendar,
    PersonRef? Lead,
    IReadOnlyList<TeamMemberResponse> Members,
    // Tickets in the team's queue that still need work: New, Open or Pending.
    int OpenTickets);

public sealed record CreateTeamRequest(string Name, int CalendarId);

/// <summary>Fields left out (null) stay as they are. Send clearLead true to leave the team without a lead.</summary>
public sealed record UpdateTeamRequest(
    string? Name = null,
    Guid? LeadId = null,
    bool? ClearLead = null,
    bool? IsActive = null);

public static class TeamEndpoints
{
    private const int NameMax = 80;
    private const string UniqueViolation = "23505";
    private static readonly TicketStatus[] OpenStatuses = [TicketStatus.New, TicketStatus.Open, TicketStatus.Pending];

    public static void MapTeamEndpoints(this IEndpointRouteBuilder app)
    {
        var teams = app.MapGroup("/api/teams").WithTags("Teams");

        teams.MapGet("", ListAsync).RequireAuthorization(Policies.AgentOrAdmin);
        teams.MapGet("/{id:int}", GetAsync).RequireAuthorization(Policies.AgentOrAdmin);
        teams.MapPost("", CreateAsync).RequireAuthorization(Policies.Admin);
        teams.MapPatch("/{id:int}", UpdateAsync).RequireAuthorization(Policies.Admin);
        teams.MapPut("/{id:int}/members/{userId:guid}", AddMemberAsync).RequireAuthorization(Policies.Admin);
        teams.MapDelete("/{id:int}/members/{userId:guid}", RemoveMemberAsync).RequireAuthorization(Policies.Admin);
    }

    private static async Task<Ok<List<TeamResponse>>> ListAsync(TicketlineDbContext db) =>
        TypedResults.Ok(await Project(db, db.Teams).ToListAsync());

    private static async Task<Results<Ok<TeamResponse>, NotFound>> GetAsync(int id, TicketlineDbContext db) =>
        await LoadAsync(db, id) is { } team ? TypedResults.Ok(team) : TypedResults.NotFound();

    private static async Task<Results<Created<TeamResponse>, ValidationProblem>> CreateAsync(
        CreateTeamRequest request,
        TicketlineDbContext db)
    {
        var errors = new Dictionary<string, string[]>();
        var name = await ValidateNameAsync(db, request.Name, exceptTeamId: null, errors);
        if (!await db.BusinessCalendars.AnyAsync(c => c.Id == request.CalendarId))
        {
            errors["calendarId"] = ["Choose a business-hours calendar from the list."];
        }
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var team = new Team { Name = name!, CalendarId = request.CalendarId };
        db.Teams.Add(team);
        if (!await TrySaveNameAsync(db))
        {
            return DuplicateName();
        }

        return TypedResults.Created($"/api/teams/{team.Id}", (await LoadAsync(db, team.Id))!);
    }

    private static async Task<Results<Ok<TeamResponse>, NotFound, ValidationProblem>> UpdateAsync(
        int id,
        UpdateTeamRequest request,
        TicketlineDbContext db)
    {
        var team = await db.Teams.FindAsync(id);
        if (team is null)
        {
            return TypedResults.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        var name = request.Name is null ? null : await ValidateNameAsync(db, request.Name, exceptTeamId: id, errors);

        if (request.LeadId is { } leadId)
        {
            if (request.ClearLead == true)
            {
                errors["leadId"] = ["Send either a new lead or clearLead, not both."];
            }
            else if (!await db.TeamMembers.AnyAsync(m => m.TeamId == id && m.UserId == leadId && m.IsActive))
            {
                errors["leadId"] = ["The lead has to be a member of the team. Add them first."];
            }
        }
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (name is not null) team.Name = name;
        if (request.LeadId is { } newLead) team.LeadId = newLead;
        if (request.ClearLead == true) team.LeadId = null;
        if (request.IsActive is { } isActive) team.IsActive = isActive;

        if (!await TrySaveNameAsync(db))
        {
            return DuplicateName();
        }

        return TypedResults.Ok((await LoadAsync(db, id))!);
    }

    /// <summary>Adds someone to the team, or brings a former member back. Doing it twice changes nothing.</summary>
    private static async Task<Results<Ok<TeamResponse>, NotFound, ValidationProblem>> AddMemberAsync(
        int id,
        Guid userId,
        TicketlineDbContext db)
    {
        if (!await db.Teams.AnyAsync(t => t.Id == id) || !await db.Users.AnyAsync(u => u.Id == userId))
        {
            return TypedResults.NotFound();
        }

        if (!await UserEndpoints.AssignableUsers(db).AnyAsync(u => u.Id == userId))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["userId"] = ["Only agents and admins can join a team."],
            });
        }

        var member = await db.TeamMembers.FindAsync(id, userId);
        if (member is null)
        {
            db.TeamMembers.Add(new TeamMember { TeamId = id, UserId = userId });
        }
        else
        {
            member.IsActive = true;
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // Someone added the same person at the same moment, which is the result we wanted anyway.
        }

        return TypedResults.Ok((await LoadAsync(db, id))!);
    }

    /// <summary>
    /// Takes someone out of the team's round-robin. The membership is kept (inactive) so their
    /// history stays, and tickets already assigned to them stay with them.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem>> RemoveMemberAsync(
        int id,
        Guid userId,
        TicketlineDbContext db)
    {
        var team = await db.Teams.FindAsync(id);
        var member = team is null ? null : await db.TeamMembers.FindAsync(id, userId);
        if (team is null || member is null)
        {
            return TypedResults.NotFound();
        }

        if (team.LeadId == userId)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["userId"] = ["This person leads the team. Choose a new lead (or clear it) before removing them."],
            });
        }

        member.IsActive = false;
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    /// <summary>Checks a team name and returns it trimmed, or null after recording the problem.</summary>
    private static async Task<string?> ValidateNameAsync(
        TicketlineDbContext db,
        string? value,
        int? exceptTeamId,
        Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors["name"] = ["This is required."];
            return null;
        }
        if (TextRules.HasControlCharacters(value))
        {
            errors["name"] = [TextRules.ControlCharactersMessage];
            return null;
        }

        var name = value.Trim();
        if (name.Length > NameMax)
        {
            errors["name"] = [$"Keep this to {NameMax} characters or fewer."];
            return null;
        }

        var lowered = name.ToLower();
        if (await db.Teams.AnyAsync(t => t.Name.ToLower() == lowered && t.Id != exceptTeamId))
        {
            errors["name"] = ["There's already a team with that name."];
            return null;
        }
        return name;
    }

    /// <summary>Saves, turning a lost race on the unique team name into false.</summary>
    private static async Task<bool> TrySaveNameAsync(TicketlineDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            return false;
        }
    }

    private static ValidationProblem DuplicateName() => TypedResults.ValidationProblem(new Dictionary<string, string[]>
    {
        ["name"] = ["There's already a team with that name."],
    });

    private static Task<TeamResponse?> LoadAsync(TicketlineDbContext db, int id) =>
        Project(db, db.Teams.Where(t => t.Id == id)).SingleOrDefaultAsync();

    private static IQueryable<TeamResponse> Project(TicketlineDbContext db, IQueryable<Team> teams) =>
        teams
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new TeamResponse(
                t.Id,
                t.Name,
                t.IsActive,
                new CalendarRef(t.Calendar.Id, t.Calendar.Name),
                t.Lead == null ? null : new PersonRef(t.Lead.Id, t.Lead.DisplayName),
                db.TeamMembers
                    .Where(m => m.TeamId == t.Id)
                    .OrderByDescending(m => m.IsActive)
                    .ThenBy(m => m.User.DisplayName)
                    .Select(m => new TeamMemberResponse(m.UserId, m.User.DisplayName, m.IsActive, m.LastAssignedAt))
                    .ToList(),
                db.Tickets.Count(x => x.TeamId == t.Id && OpenStatuses.Contains(x.Status))));
}
