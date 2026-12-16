using System.Net;
using Microsoft.AspNetCore.Mvc;
using Ticketline.Api.Auth;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class TeamEndpointTests(PostgresApiFactory factory)
{
    // ---------- Who can do what ----------

    [Fact]
    public async Task Staff_and_signed_out_visitors_cannot_see_teams()
    {
        using var anonymous = factory.CreateClient();
        using var staff = await factory.SignInAsync(TestUsers.Staff);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/teams")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/teams")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"/api/teams/{TeamIds.ServiceDesk}")).StatusCode);
    }

    [Fact]
    public async Task Agents_can_read_teams_but_only_admins_change_them()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var tom = await factory.UserIdAsync(TestUsers.Agent);
        var members = $"/api/teams/{TeamIds.ServiceDesk}/members/{tom}";

        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/teams")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"/api/teams/{TeamIds.ServiceDesk}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await agent.PostJsonAsync("/api/teams", new CreateTeamRequest($"Sneaky {Token()}", CalendarIds.UkEnglandAndWales))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await agent.PatchJsonAsync($"/api/teams/{TeamIds.ServiceDesk}", new UpdateTeamRequest(Name: "Renamed"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PutAsync(members, content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.DeleteAsync(members)).StatusCode);
    }

    // ---------- Reading ----------

    [Fact]
    public async Task Teams_show_their_calendar_lead_members_and_open_tickets()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        using var staff = await factory.SignInAsync(TestUsers.Staff);

        var teams = await agent.GetJsonAsync<List<TeamResponse>>("/api/teams");
        var serviceDesk = teams.Single(t => t.Id == TeamIds.ServiceDesk);
        Assert.Equal("Service Desk", serviceDesk.Name);
        Assert.True(serviceDesk.IsActive);
        Assert.Equal(new CalendarRef(CalendarIds.UkEnglandAndWales, "UK – England & Wales"), serviceDesk.Calendar);
        Assert.Equal("Alex Morgan", serviceDesk.Lead?.DisplayName);
        Assert.Contains(serviceDesk.Members, m => m.DisplayName == "Tom Reid" && m.IsActive);
        Assert.Contains(serviceDesk.Members, m => m.DisplayName == "Alex Morgan" && m.IsActive);
        Assert.Contains(teams, t => t.Id == TeamIds.DesktopSupport);
        Assert.Contains(teams, t => t.Id == TeamIds.Infrastructure);

        // Open tickets counts New, Open and Pending in the team's queue.
        var team = await admin.CreateTeamAsync();
        var ticket = await staff.RaiseAsync($"Counted {Token()}");
        var moved = await admin.PatchJsonAsync($"/api/tickets/{ticket.Id}", new UpdateTicketRequest(ticket.Version, TeamId: team.Id));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal(1, (await agent.TeamAsync(team.Id)).OpenTickets);

        var resolved = await admin.MoveAsync(await moved.ReadJsonAsync<TicketDetail>(), TicketStatus.Resolved, "Sorted.");
        Assert.Equal(TicketStatus.Resolved, resolved.Status);
        Assert.Equal(0, (await agent.TeamAsync(team.Id)).OpenTickets);
    }

    [Fact]
    public async Task An_unknown_team_is_not_found()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var (agentId, _) = await factory.CreateUserAsync(Roles.Agent);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/teams/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PatchJsonAsync("/api/teams/999999", new UpdateTeamRequest(Name: $"Ghost {Token()}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync($"/api/teams/999999/members/{agentId}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/teams/999999/members/{agentId}")).StatusCode);
    }

    // ---------- Creating and editing ----------

    [Fact]
    public async Task Admins_can_create_a_team()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var name = $"Field Engineers {Token()}";

        var response = await admin.PostJsonAsync("/api/teams", new CreateTeamRequest($"  {name}  ", CalendarIds.UkEnglandAndWales));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var team = await response.ReadJsonAsync<TeamResponse>();
        Assert.Equal($"/api/teams/{team.Id}", response.Headers.Location?.ToString());
        Assert.Equal(name, team.Name);
        Assert.True(team.IsActive);
        Assert.Equal(CalendarIds.UkEnglandAndWales, team.Calendar.Id);
        Assert.Null(team.Lead);
        Assert.Empty(team.Members);
        Assert.Equal(0, team.OpenTickets);
    }

    [Fact]
    public async Task A_new_team_needs_a_sensible_unique_name_and_a_real_calendar()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var calendar = CalendarIds.UkEnglandAndWales;

        await AssertInvalidAsync(admin.PostJsonAsync("/api/teams", new { calendarId = calendar }), "name");
        await AssertInvalidAsync(admin.PostJsonAsync("/api/teams", new CreateTeamRequest("   ", calendar)), "name");
        await AssertInvalidAsync(admin.PostJsonAsync("/api/teams", new CreateTeamRequest(new string('x', 81), calendar)), "name");
        await AssertInvalidAsync(admin.PostJsonAsync("/api/teams", new CreateTeamRequest("Bad\u0000name", calendar)), "name");
        await AssertInvalidAsync(admin.PostJsonAsync("/api/teams", new CreateTeamRequest("sErViCe DeSk", calendar)), "name");
        await AssertInvalidAsync(admin.PostJsonAsync("/api/teams", new CreateTeamRequest($"No hours {Token()}", 999_999)), "calendarId");
    }

    [Fact]
    public async Task Admins_can_rename_choose_a_lead_and_switch_a_team_off()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var team = await admin.CreateTeamAsync();
        var (lead, _) = await factory.CreateUserAsync(Roles.Agent);
        await admin.AddMemberAsync(team.Id, lead);
        var newName = $"Renamed {Token()}";

        var updated = await PatchAsync(admin, team.Id, new UpdateTeamRequest(Name: newName, LeadId: lead));
        Assert.Equal(newName, updated.Name);
        Assert.Equal(lead, updated.Lead?.Id);

        var off = await PatchAsync(admin, team.Id, new UpdateTeamRequest(IsActive: false));
        Assert.False(off.IsActive);
        Assert.Equal(newName, off.Name);      // untouched fields stay as they were
        Assert.Equal(lead, off.Lead?.Id);

        var noLead = await PatchAsync(admin, team.Id, new UpdateTeamRequest(ClearLead: true, IsActive: true));
        Assert.Null(noLead.Lead);
        Assert.True(noLead.IsActive);
    }

    [Fact]
    public async Task Team_edits_are_checked()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var team = await admin.CreateTeamAsync();
        var (member, _) = await factory.CreateUserAsync(Roles.Agent);
        var (outsider, _) = await factory.CreateUserAsync(Roles.Agent);
        var (former, _) = await factory.CreateUserAsync(Roles.Agent);
        await admin.AddMemberAsync(team.Id, member);
        await admin.AddMemberAsync(team.Id, former);
        await admin.RemoveMemberAsync(team.Id, former);
        var url = $"/api/teams/{team.Id}";

        await AssertInvalidAsync(admin.PatchJsonAsync(url, new UpdateTeamRequest(Name: "")), "name");
        await AssertInvalidAsync(admin.PatchJsonAsync(url, new UpdateTeamRequest(Name: "Desktop support")), "name");
        await AssertInvalidAsync(admin.PatchJsonAsync(url, new UpdateTeamRequest(Name: new string('x', 81))), "name");
        await AssertInvalidAsync(admin.PatchJsonAsync(url, new UpdateTeamRequest(LeadId: outsider)), "leadId");
        await AssertInvalidAsync(admin.PatchJsonAsync(url, new UpdateTeamRequest(LeadId: former)), "leadId");
        await AssertInvalidAsync(admin.PatchJsonAsync(url, new UpdateTeamRequest(LeadId: member, ClearLead: true)), "leadId");

        // A team can keep its own name with different capitals.
        var recased = await PatchAsync(admin, team.Id, new UpdateTeamRequest(Name: team.Name.ToUpperInvariant()));
        Assert.Equal(team.Name.ToUpperInvariant(), recased.Name);
    }

    // ---------- Members ----------

    [Fact]
    public async Task Adding_a_member_is_for_agents_and_admins_and_safe_to_repeat()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var team = await admin.CreateTeamAsync();
        var (agent, _) = await factory.CreateUserAsync(Roles.Agent);
        var (otherAdmin, _) = await factory.CreateUserAsync(Roles.Admin);
        var priya = await factory.UserIdAsync(TestUsers.Staff);

        var staffAdded = await admin.PutAsync($"/api/teams/{team.Id}/members/{priya}", null);
        var unknownPerson = await admin.PutAsync($"/api/teams/{team.Id}/members/{Guid.NewGuid()}", null);
        await admin.AddMemberAsync(team.Id, agent);
        await admin.AddMemberAsync(team.Id, otherAdmin);
        var again = await admin.AddMemberAsync(team.Id, agent);

        Assert.Equal(HttpStatusCode.BadRequest, staffAdded.StatusCode);
        Assert.Contains("userId", (await staffAdded.ReadJsonAsync<ValidationProblemDetails>()).Errors.Keys);
        Assert.Equal(HttpStatusCode.NotFound, unknownPerson.StatusCode);
        Assert.Equal(2, again.Members.Count);
        Assert.All(again.Members, m => Assert.True(m.IsActive));
        Assert.DoesNotContain(again.Members, m => m.Id == priya);
    }

    [Fact]
    public async Task Removing_a_member_keeps_their_history_and_protects_the_lead()
    {
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var team = await admin.CreateTeamAsync();
        var (lead, _) = await factory.CreateUserAsync(Roles.Agent);
        var (member, _) = await factory.CreateUserAsync(Roles.Agent);
        var (stranger, _) = await factory.CreateUserAsync(Roles.Agent);
        await admin.AddMemberAsync(team.Id, lead);
        await admin.AddMemberAsync(team.Id, member);
        await PatchAsync(admin, team.Id, new UpdateTeamRequest(LeadId: lead));

        var removeLead = await admin.DeleteAsync($"/api/teams/{team.Id}/members/{lead}");
        var removeStranger = await admin.DeleteAsync($"/api/teams/{team.Id}/members/{stranger}");
        await admin.RemoveMemberAsync(team.Id, member);
        await admin.RemoveMemberAsync(team.Id, member); // already out: still fine

        Assert.Equal(HttpStatusCode.BadRequest, removeLead.StatusCode);
        Assert.Contains("userId", (await removeLead.ReadJsonAsync<ValidationProblemDetails>()).Errors.Keys);
        Assert.Equal(HttpStatusCode.NotFound, removeStranger.StatusCode);
        var after = await admin.TeamAsync(team.Id);
        Assert.Contains(after.Members, m => m.Id == member && !m.IsActive);
        Assert.Contains(after.Members, m => m.Id == lead && m.IsActive);

        // Changing the lead first lets them go; adding them back reactivates the same membership.
        await PatchAsync(admin, team.Id, new UpdateTeamRequest(ClearLead: true));
        await admin.RemoveMemberAsync(team.Id, lead);
        var back = await admin.AddMemberAsync(team.Id, member);
        Assert.Contains(back.Members, m => m.Id == member && m.IsActive);
        Assert.Contains(back.Members, m => m.Id == lead && !m.IsActive);
        Assert.Equal(2, back.Members.Count);
    }

    private static async Task<TeamResponse> PatchAsync(HttpClient admin, int teamId, UpdateTeamRequest request)
    {
        var response = await admin.PatchJsonAsync($"/api/teams/{teamId}", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<TeamResponse>();
    }

    private static async Task AssertInvalidAsync(Task<HttpResponseMessage> request, string field)
    {
        var response = await request;
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadJsonAsync<ValidationProblemDetails>();
        Assert.Contains(field, problem.Errors.Keys);
    }
}
