using System.Net;
using Microsoft.AspNetCore.Mvc;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests;

/// <summary>
/// Teams on tickets, using the demo teams: Desktop Support has only Tom, Infrastructure has only Alex,
/// and Service Desk has both.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class TicketTeamTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task Auto_assignment_leaves_a_ticket_new_and_picking_it_up_opens_it()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var hardware = await staff.CategoryIdAsync("Hardware");
        var tom = await factory.UserIdAsync(TestUsers.Agent);
        var alex = await factory.UserIdAsync(TestUsers.Admin);

        var forTom = await staff.RaiseInAsync(hardware);
        var forAlex = await staff.RaiseInAsync(hardware);
        Assert.All(new[] { forTom, forAlex }, t =>
        {
            Assert.Equal(new TeamRef(TeamIds.DesktopSupport, "Desktop Support"), t.Team);
            Assert.Equal(tom, t.Assignee?.Id);
            Assert.Equal(TicketStatus.New, t.Status);
        });

        // Assigning by hand opens a New ticket, even when it's to the person it was routed to.
        var pickedUp = await AssignAsync(agent, forTom, tom);
        var handedOn = await AssignAsync(agent, forAlex, alex);

        Assert.Equal((TicketStatus.Open, tom), (pickedUp.Status, pickedUp.Assignee?.Id));
        Assert.Equal((TicketStatus.Open, alex), (handedOn.Status, handedOn.Assignee?.Id));
    }

    [Fact]
    public async Task Tickets_agents_log_for_someone_else_are_auto_assigned_too()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var priya = await factory.UserIdAsync(TestUsers.Staff);
        var network = await agent.CategoryIdAsync("Network");

        var response = await agent.PostJsonAsync("/api/tickets", new CreateTicketRequest(
            $"Wi-Fi drops on floor 3 {Token()}", "Phoned in by Priya.", network, Urgency.High, RequesterId: priya));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ticket = await response.ReadJsonAsync<TicketDetail>();
        Assert.Equal(priya, ticket.Requester.Id);
        Assert.Equal("Infrastructure", ticket.Team?.Name);
        Assert.Equal("Alex Morgan", ticket.Assignee?.DisplayName); // the only Infrastructure member
        Assert.Equal(TicketStatus.New, ticket.Status);
    }

    [Fact]
    public async Task The_list_can_be_filtered_by_team()
    {
        var token = Token();
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var hardware = await staff.RaiseInAsync(await staff.CategoryIdAsync("Hardware"), $"Monitor {token}");
        var software = await staff.RaiseInAsync(await staff.CategoryIdAsync("Software"), $"Excel {token}");
        var network = await staff.RaiseInAsync(await staff.CategoryIdAsync("Network"), $"VPN {token}");

        var desktop = await agent.ListAsync($"search={token}&teamId={TeamIds.DesktopSupport}");
        var serviceDesk = await agent.ListAsync($"search={token}&teamId={TeamIds.ServiceDesk}");
        var all = await agent.ListAsync($"search={token}");
        var staffFiltered = await staff.ListAsync($"search={token}&teamId={TeamIds.Infrastructure}");

        Assert.Equal([hardware.Id], desktop.Items.Select(t => t.Id));
        Assert.Equal([software.Id], serviceDesk.Items.Select(t => t.Id));
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(new TeamRef(TeamIds.DesktopSupport, "Desktop Support"), desktop.Items.Single().Team);
        Assert.Equal([network.Id], staffFiltered.Items.Select(t => t.Id)); // staff can filter their own tickets
    }

    [Fact]
    public async Task Moving_team_keeps_an_assignee_who_is_in_it_and_clears_one_who_is_not()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var software = await staff.CategoryIdAsync("Software");
        var tom = await factory.UserIdAsync(TestUsers.Agent);
        var alex = await factory.UserIdAsync(TestUsers.Admin);
        var withTom = await AssignAsync(agent, await staff.RaiseInAsync(software), tom);
        var withAlex = await AssignAsync(agent, await staff.RaiseInAsync(software), alex);

        // Tom is in Desktop Support; Alex isn't.
        var kept = await MoveTeamAsync(agent, withTom, TeamIds.DesktopSupport);
        var cleared = await MoveTeamAsync(agent, withAlex, TeamIds.DesktopSupport);
        var unchanged = await MoveTeamAsync(agent, kept, TeamIds.DesktopSupport); // same team: nothing to check

        Assert.Equal(("Desktop Support", tom), (kept.Team?.Name, kept.Assignee?.Id));
        Assert.Equal("Desktop Support", cleared.Team?.Name);
        Assert.Null(cleared.Assignee);
        Assert.Equal(TicketStatus.Open, cleared.Status); // the ticket was already being worked; it waits in the new queue
        Assert.Equal(tom, unchanged.Assignee?.Id);
    }

    [Fact]
    public async Task Moving_to_an_unknown_or_inactive_team_is_rejected()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        using var admin = await factory.SignInAsync(TestUsers.Admin);
        var ticket = await staff.RaiseAsync($"Team move {Token()}");
        var retired = await admin.CreateTeamAsync();
        var deactivate = await admin.PatchJsonAsync($"/api/teams/{retired.Id}", new UpdateTeamRequest(IsActive: false));
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        var unknown = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}", new UpdateTicketRequest(ticket.Version, TeamId: 999_999));
        var inactive = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}", new UpdateTicketRequest(ticket.Version, TeamId: retired.Id));

        foreach (var response in new[] { unknown, inactive })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.ReadJsonAsync<ValidationProblemDetails>();
            Assert.Contains("teamId", problem.Errors.Keys);
        }
    }

    private static async Task<TicketDetail> AssignAsync(HttpClient agent, TicketDetail ticket, Guid assignee)
    {
        var response = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/assign", new AssignTicketRequest(ticket.Version, assignee));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    private static async Task<TicketDetail> MoveTeamAsync(HttpClient agent, TicketDetail ticket, int teamId)
    {
        var response = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}", new UpdateTicketRequest(ticket.Version, TeamId: teamId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }
}
