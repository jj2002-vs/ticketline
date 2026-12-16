using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests;

/// <summary>
/// Round-robin auto-assignment. Each test runs on its own database so it can add categories and
/// know exactly who is next in line.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class AssignmentTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task New_tickets_go_round_the_team_to_whoever_has_waited_longest()
    {
        await using var app = await IsolatedApp.StartAsync(factory);
        using var admin = await app.Factory.SignInAsync(TestUsers.Admin);
        using var staff = await app.Factory.SignInAsync(TestUsers.Staff);
        var team = await admin.CreateTeamAsync();
        var agents = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var (id, _) = await app.Factory.CreateUserAsync(Roles.Agent);
            await admin.AddMemberAsync(team.Id, id);
            agents.Add(id);
        }
        var category = await app.Factory.CreateCategoryAsync(team.Id);

        // Nobody has had a ticket yet, so ties go by user id (PostgreSQL orders uuids like their text).
        var byId = agents.OrderBy(a => a.ToString(), StringComparer.Ordinal).ToList();
        var firstSix = new List<TicketDetail>();
        for (var i = 0; i < 6; i++)
        {
            firstSix.Add(await staff.RaiseInAsync(category));
        }

        Assert.Equal([.. byId, .. byId], firstSix.Select(t => t.Assignee!.Id));
        Assert.All(firstSix, t =>
        {
            Assert.Equal(TicketStatus.New, t.Status);
            Assert.Equal(new TeamRef(team.Id, team.Name), t.Team);
        });
        Assert.All((await admin.TeamAsync(team.Id)).Members, m => Assert.NotNull(m.LastAssignedAt));

        // After that it's whoever has waited longest: never assigned first (admins count too), then the oldest.
        var (newcomer, _) = await app.Factory.CreateUserAsync(Roles.Admin);
        await admin.AddMemberAsync(team.Id, newcomer);
        await app.Factory.SetLastAssignedAsync(team.Id, byId[2], new DateTimeOffset(2020, 1, 1, 9, 0, 0, TimeSpan.Zero));
        await app.Factory.SetLastAssignedAsync(team.Id, byId[0], new DateTimeOffset(2021, 1, 1, 9, 0, 0, TimeSpan.Zero));

        var nextThree = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            nextThree.Add((await staff.RaiseInAsync(category)).Assignee!.Id);
        }

        Assert.Equal([newcomer, byId[2], byId[0]], nextThree);
    }

    [Fact]
    public async Task Inactive_members_are_skipped_until_they_are_added_back()
    {
        await using var app = await IsolatedApp.StartAsync(factory);
        using var admin = await app.Factory.SignInAsync(TestUsers.Admin);
        using var staff = await app.Factory.SignInAsync(TestUsers.Staff);
        var team = await admin.CreateTeamAsync();
        var (stays, _) = await app.Factory.CreateUserAsync(Roles.Agent);
        var (leaves, _) = await app.Factory.CreateUserAsync(Roles.Agent);
        await admin.AddMemberAsync(team.Id, stays);
        await admin.AddMemberAsync(team.Id, leaves);
        await admin.RemoveMemberAsync(team.Id, leaves);
        var category = await app.Factory.CreateCategoryAsync(team.Id);

        var whileAway = new[] { await staff.RaiseInAsync(category), await staff.RaiseInAsync(category) };
        await admin.AddMemberAsync(team.Id, leaves);
        var afterReturning = await staff.RaiseInAsync(category);

        Assert.All(whileAway, t => Assert.Equal(stays, t.Assignee?.Id));
        Assert.Equal(leaves, afterReturning.Assignee?.Id); // never had one, so they're first in line again
    }

    [Fact]
    public async Task Tickets_wait_unassigned_in_the_queue_when_nobody_can_take_them()
    {
        await using var app = await IsolatedApp.StartAsync(factory);
        using var admin = await app.Factory.SignInAsync(TestUsers.Admin);
        using var staff = await app.Factory.SignInAsync(TestUsers.Staff);

        // No members at all.
        var empty = await admin.CreateTeamAsync();

        // Only a staff member (added straight to the database; the API won't allow it) and a former agent.
        var staffOnly = await admin.CreateTeamAsync();
        var (formerAgent, _) = await app.Factory.CreateUserAsync(Roles.Agent);
        await admin.AddMemberAsync(staffOnly.Id, formerAgent);
        await admin.RemoveMemberAsync(staffOnly.Id, formerAgent);
        var priya = await app.Factory.UserIdAsync(TestUsers.Staff);
        await using (var scope = app.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            db.TeamMembers.Add(new TeamMember { TeamId = staffOnly.Id, UserId = priya });
            await db.SaveChangesAsync();
        }

        // A switched-off team keeps its queue but hands out no work.
        var inactive = await admin.CreateTeamAsync();
        var (idleAgent, _) = await app.Factory.CreateUserAsync(Roles.Agent);
        await admin.AddMemberAsync(inactive.Id, idleAgent);
        var deactivate = await admin.PatchJsonAsync($"/api/teams/{inactive.Id}", new UpdateTeamRequest(IsActive: false));
        Assert.Equal(System.Net.HttpStatusCode.OK, deactivate.StatusCode);

        var intoEmpty = await staff.RaiseInAsync(await app.Factory.CreateCategoryAsync(empty.Id));
        var intoStaffOnly = await staff.RaiseInAsync(await app.Factory.CreateCategoryAsync(staffOnly.Id));
        var intoInactive = await staff.RaiseInAsync(await app.Factory.CreateCategoryAsync(inactive.Id));
        var noTeam = await staff.RaiseInAsync(await app.Factory.CreateCategoryAsync(teamId: null));

        Assert.Equal(empty.Id, intoEmpty.Team?.Id);
        Assert.Equal(staffOnly.Id, intoStaffOnly.Team?.Id);
        Assert.Equal(inactive.Id, intoInactive.Team?.Id);
        Assert.Null(noTeam.Team);
        Assert.All(new[] { intoEmpty, intoStaffOnly, intoInactive, noTeam }, t =>
        {
            Assert.Null(t.Assignee);
            Assert.Equal(TicketStatus.New, t.Status);
        });
    }

    [Fact]
    public async Task Parallel_creations_spread_evenly_with_nobody_picked_twice_in_a_round()
    {
        const int Members = 5, Rounds = 3;
        await using var app = await IsolatedApp.StartAsync(factory);
        using var admin = await app.Factory.SignInAsync(TestUsers.Admin);
        var team = await admin.CreateTeamAsync();
        var agents = new List<Guid>();
        for (var i = 0; i < Members; i++)
        {
            var (id, _) = await app.Factory.CreateUserAsync(Roles.Agent);
            await admin.AddMemberAsync(team.Id, id);
            agents.Add(id);
        }
        var category = await app.Factory.CreateCategoryAsync(team.Id);

        var clients = new List<HttpClient>();
        for (var i = 0; i < Members * Rounds; i++)
        {
            clients.Add(await app.Factory.SignInAsync(TestUsers.Staff));
        }
        try
        {
            var tickets = await Task.WhenAll(clients.Select(client => client.RaiseInAsync(category)));

            // Each creation holds the member locks until its insert commits, so ticket numbers follow the
            // order people were picked: every block of five in a row must be five different people.
            var rounds = tickets.OrderBy(t => t.Id).Chunk(Members).ToList();
            Assert.Equal(Rounds, rounds.Count);
            Assert.All(rounds, round => Assert.Equal(Members, round.Select(t => t.Assignee!.Id).Distinct().Count()));
            Assert.All(agents, agent => Assert.Equal(Rounds, tickets.Count(t => t.Assignee?.Id == agent)));
            Assert.All(tickets, t => Assert.Equal(TicketStatus.New, t.Status));
        }
        finally
        {
            clients.ForEach(c => c.Dispose());
        }
    }

    [Fact]
    public async Task Auto_assignment_can_be_switched_off_and_tickets_still_join_the_team_queue()
    {
        await using var app = await IsolatedApp.StartAsync(factory, autoAssign: false);
        using var admin = await app.Factory.SignInAsync(TestUsers.Admin);
        using var staff = await app.Factory.SignInAsync(TestUsers.Staff);
        var team = await admin.CreateTeamAsync();
        var (agent, _) = await app.Factory.CreateUserAsync(Roles.Agent);
        await admin.AddMemberAsync(team.Id, agent);

        var ticket = await staff.RaiseInAsync(await app.Factory.CreateCategoryAsync(team.Id));

        Assert.Equal(team.Id, ticket.Team?.Id);
        Assert.Null(ticket.Assignee);
        await using var scope = app.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        Assert.Null(await db.TeamMembers.Where(m => m.TeamId == team.Id).Select(m => m.LastAssignedAt).SingleAsync());
    }
}
