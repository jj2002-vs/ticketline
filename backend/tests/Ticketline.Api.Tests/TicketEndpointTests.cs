using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class TicketEndpointTests(PostgresApiFactory factory)
{
    // ---------- Raising tickets ----------

    [Fact]
    public async Task Staff_can_raise_a_ticket()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var hardware = await CategoryIdAsync(staff, "Hardware");

        var response = await staff.PostJsonAsync("/api/tickets", new CreateTicketRequest(
            $"Laptop won't boot {Token()}", "Black screen after the update.", hardware, Urgency.High,
            AffectedDevice: "LAPTOP-0142", Location: "Room 2.14"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        var ticket = JsonSerializer.Deserialize<TicketDetail>(json, TestJson.Options)!;
        Assert.Equal($"/api/tickets/{ticket.Id}", response.Headers.Location?.ToString());
        Assert.Contains($"\"reference\":\"TL-{ticket.Id}\"", json);
        Assert.True(ticket.Id >= 1001);
        Assert.Equal(TicketStatus.New, ticket.Status);
        Assert.Equal(Impact.Low, ticket.Impact);          // until an agent assesses it
        Assert.Equal(Urgency.High, ticket.Urgency);
        Assert.Equal(Priority.Medium, ticket.Priority);   // Low impact × High urgency
        Assert.Equal("Hardware", ticket.Category.Name);
        Assert.Equal("Finance", ticket.Department);       // copied from Priya's profile
        Assert.Equal("LAPTOP-0142", ticket.AffectedDevice);
        Assert.Equal("Room 2.14", ticket.Location);
        Assert.Equal("Priya Shah", ticket.Requester.DisplayName);
        // Hardware routes to Desktop Support, where Tom is the only member: he gets it, but it stays New.
        Assert.Equal("Desktop Support", ticket.Team?.Name);
        Assert.Equal("Tom Reid", ticket.Assignee?.DisplayName);
    }

    [Fact]
    public async Task A_ticket_needs_a_title_and_a_real_category()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var hardware = await CategoryIdAsync(staff, "Hardware");

        var noTitle = await staff.PostJsonAsync("/api/tickets",
            new { description = "Something broke", categoryId = hardware, urgency = "High" });
        var unknownCategory = await staff.PostJsonAsync("/api/tickets",
            new CreateTicketRequest($"Bad category {Token()}", "Details", 99_999, Urgency.Low));

        Assert.Equal(HttpStatusCode.BadRequest, noTitle.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownCategory.StatusCode);
    }

    [Fact]
    public async Task Staff_cannot_set_impact_or_raise_tickets_for_someone_else()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var hardware = await CategoryIdAsync(staff, "Hardware");

        var withImpact = await staff.PostJsonAsync("/api/tickets", new CreateTicketRequest(
            $"Impact {Token()}", "Details", hardware, Urgency.Low, Impact: Impact.High));
        var forSomeoneElse = await staff.PostJsonAsync("/api/tickets", new CreateTicketRequest(
            $"On behalf {Token()}", "Details", hardware, Urgency.Low, RequesterId: Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Forbidden, withImpact.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forSomeoneElse.StatusCode);
    }

    [Fact]
    public async Task The_standard_categories_are_available()
    {
        using var staff = await SignInAsync(TestUsers.Staff);

        var categories = await staff.GetJsonAsync<List<CategoryResponse>>("/api/categories");

        Assert.Equal(
            ["Hardware", "Software", "Network", "Accounts & access", "Email", "Printing", "Other"],
            categories.Select(c => c.Name));
    }

    // ---------- Who sees what ----------

    [Fact]
    public async Task Staff_only_see_their_own_tickets()
    {
        var token = Token();
        var otherEmail = await CreateStaffUserAsync();
        using var priya = await SignInAsync(TestUsers.Staff);
        using var other = await SignInAsync(otherEmail);
        using var agent = await SignInAsync(TestUsers.Agent);
        var mine = await RaiseAsync(priya, $"Priya {token}");
        var theirs = await RaiseAsync(other, $"Other {token}");

        var priyaList = await priya.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?search={token}");
        var priyaPeek = await priya.GetAsync($"/api/tickets/{theirs.Id}");
        var priyaWithdraw = await priya.PostJsonAsync($"/api/tickets/{theirs.Id}/status",
            new ChangeStatusRequest(theirs.Version, TicketStatus.Closed));
        var agentList = await agent.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?search={token}");

        Assert.Equal([mine.Id], priyaList.Items.Select(t => t.Id));
        Assert.Equal(1, priyaList.TotalCount);
        Assert.Equal(HttpStatusCode.NotFound, priyaPeek.StatusCode);   // 404, not 403: no hint it exists
        Assert.Equal(HttpStatusCode.NotFound, priyaWithdraw.StatusCode);
        Assert.Equal(2, agentList.TotalCount);
    }

    [Fact]
    public async Task Agents_can_filter_by_status_and_find_tickets_by_reference()
    {
        var token = Token();
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var stillNew = await RaiseAsync(staff, $"New one {token}");
        var opened = await RaiseAsync(staff, $"Opened one {token}");
        var tom = await AgentIdAsync(agent, "Tom Reid");
        var assign = await agent.PostJsonAsync($"/api/tickets/{opened.Id}/assign", new AssignTicketRequest(opened.Version, tom));
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);

        var openOnly = await agent.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?search={token}&status=Open");
        var newOnly = await agent.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?search={token}&status=New");
        var both = await agent.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?search={token}&status=New&status=Open");
        var mineAssigned = await agent.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?search={token}&assignee=me");
        var byReference = await agent.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?search=TL-{stillNew.Id}");

        Assert.Equal([opened.Id], openOnly.Items.Select(t => t.Id));
        Assert.Equal([stillNew.Id], newOnly.Items.Select(t => t.Id));
        Assert.Equal(2, both.TotalCount);
        // Software routes to Service Desk's round-robin, so the "new" ticket may already be Tom's (still New).
        int[] expectedMine = stillNew.Assignee?.Id == tom ? [opened.Id, stillNew.Id] : [opened.Id];
        Assert.Equal(expectedMine, mineAssigned.Items.Select(t => t.Id));
        Assert.Contains(byReference.Items, t => t.Id == stillNew.Id);
    }

    [Fact]
    public async Task Unknown_sort_or_assignee_filters_are_rejected()
    {
        using var agent = await SignInAsync(TestUsers.Agent);

        var badSort = await agent.GetAsync("/api/tickets?sort=bogus");
        var badAssignee = await agent.GetAsync("/api/tickets?assignee=bogus");

        Assert.Equal(HttpStatusCode.BadRequest, badSort.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badAssignee.StatusCode);
    }

    // ---------- Agent edits and assignment ----------

    [Fact]
    public async Task Raising_impact_recalculates_the_priority()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Whole floor offline {Token()}", Urgency.High);
        Assert.Equal(Priority.Medium, ticket.Priority);

        var response = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}",
            new UpdateTicketRequest(ticket.Version, Impact: Impact.High));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadJsonAsync<TicketDetail>();
        Assert.Equal(Impact.High, updated.Impact);
        Assert.Equal(Priority.Critical, updated.Priority);
    }

    [Fact]
    public async Task Staff_cannot_edit_ticket_fields()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Edit attempt {Token()}");

        var response = await staff.PatchJsonAsync($"/api/tickets/{ticket.Id}",
            new UpdateTicketRequest(ticket.Version, Title: "Changed"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Only_agents_and_admins_can_be_assigned()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);

        var agents = await agent.GetJsonAsync<List<PersonRef>>("/api/agents");
        var staffAsking = await staff.GetAsync("/api/agents");

        Assert.Contains(agents, a => a.DisplayName == "Tom Reid");
        Assert.Contains(agents, a => a.DisplayName == "Alex Morgan");
        Assert.DoesNotContain(agents, a => a.DisplayName == "Priya Shah");
        Assert.Equal(HttpStatusCode.Forbidden, staffAsking.StatusCode);
    }

    [Fact]
    public async Task Assigning_a_new_ticket_opens_it()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Assign me {Token()}");
        var tom = await AgentIdAsync(agent, "Tom Reid");

        var toStaff = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/assign",
            new AssignTicketRequest(ticket.Version, ticket.Requester.Id));
        var toTom = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/assign",
            new AssignTicketRequest(ticket.Version, tom));

        Assert.Equal(HttpStatusCode.BadRequest, toStaff.StatusCode);
        Assert.Equal(HttpStatusCode.OK, toTom.StatusCode);
        var assigned = await toTom.ReadJsonAsync<TicketDetail>();
        Assert.Equal(TicketStatus.Open, assigned.Status);
        Assert.Equal("Tom Reid", assigned.Assignee?.DisplayName);

        var unassign = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/assign",
            new AssignTicketRequest(assigned.Version, null));
        var unassigned = await unassign.ReadJsonAsync<TicketDetail>();
        Assert.Null(unassigned.Assignee);
        Assert.Equal(TicketStatus.Open, unassigned.Status);
    }

    [Fact]
    public async Task Saving_over_someone_elses_change_is_a_conflict()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Two editors {Token()}");

        var first = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}",
            new UpdateTicketRequest(ticket.Version, Title: $"First edit {Token()}"));
        var second = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}",
            new UpdateTicketRequest(ticket.Version, Title: $"Second edit {Token()}"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotEqual(ticket.Version, (await first.ReadJsonAsync<TicketDetail>()).Version);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    // ---------- Status changes ----------

    [Fact]
    public async Task Resolving_needs_a_note_and_staff_can_reopen()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Printer jam {Token()}");

        var withoutNote = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version, TicketStatus.Resolved));
        Assert.Equal(HttpStatusCode.BadRequest, withoutNote.StatusCode);

        var resolve = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version, TicketStatus.Resolved, "Cleared the jam and replaced the roller."));
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        var resolved = await resolve.ReadJsonAsync<TicketDetail>();
        Assert.Equal(TicketStatus.Resolved, resolved.Status);
        Assert.NotNull(resolved.ResolvedAt);
        Assert.Equal("Cleared the jam and replaced the roller.", resolved.Resolution);

        var reopen = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(resolved.Version, TicketStatus.Open));
        Assert.Equal(HttpStatusCode.OK, reopen.StatusCode);
        var reopened = await reopen.ReadJsonAsync<TicketDetail>();
        Assert.Equal(TicketStatus.Open, reopened.Status);
        Assert.Null(reopened.Resolution);
        Assert.Null(reopened.ResolvedAt);
    }

    [Fact]
    public async Task Staff_cannot_work_their_own_tickets()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Self-service {Token()}");

        var response = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version, TicketStatus.Open));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Closed_tickets_stay_closed()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Duplicate {Token()}");

        var close = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version, TicketStatus.Closed, "Duplicate of another ticket."));
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        var closed = await close.ReadJsonAsync<TicketDetail>();
        Assert.NotNull(closed.ClosedAt);

        var reopen = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(closed.Version, TicketStatus.Open));
        Assert.Equal(HttpStatusCode.BadRequest, reopen.StatusCode);
    }

    [Fact]
    public async Task Staff_can_withdraw_an_open_ticket()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Fixed itself {Token()}");
        var tom = await AgentIdAsync(agent, "Tom Reid");
        var assigned = await (await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/assign",
            new AssignTicketRequest(ticket.Version, tom))).ReadJsonAsync<TicketDetail>();
        Assert.Equal(TicketStatus.Open, assigned.Status);

        var withdraw = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(assigned.Version, TicketStatus.Closed));

        Assert.Equal(HttpStatusCode.OK, withdraw.StatusCode);
        var closed = await withdraw.ReadJsonAsync<TicketDetail>();
        Assert.Equal(TicketStatus.Closed, closed.Status);
        Assert.Equal("Withdrawn by the requester.", closed.Resolution);
    }

    [Fact]
    public async Task Resolved_tickets_close_themselves_after_seven_days()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Auto-close {Token()}");
        var resolve = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version, TicketStatus.Resolved, "Reset the password."));
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        var now = DateTimeOffset.UtcNow;

        // Scoped to this ticket, so the run doesn't close other tests' Resolved tickets in the shared database.
        await factory.CloseStaleResolvedAsync(now.AddDays(6), ticket.Id);
        var afterSixDays = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");
        await factory.CloseStaleResolvedAsync(now.AddDays(8), ticket.Id);
        var afterEightDays = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");

        Assert.Equal(TicketStatus.Resolved, afterSixDays.Status);
        Assert.Equal(TicketStatus.Closed, afterEightDays.Status);
        Assert.NotNull(afterEightDays.ClosedAt);
        Assert.Equal("Reset the password.", afterEightDays.Resolution);
    }

    // ---------- Helpers ----------

    private static string Token() => Guid.NewGuid().ToString("N")[..12];

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = factory.CreateClient();
        var response = await client.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<int> CategoryIdAsync(HttpClient client, string name) =>
        (await client.GetJsonAsync<List<CategoryResponse>>("/api/categories")).Single(c => c.Name == name).Id;

    private static async Task<Guid> AgentIdAsync(HttpClient agent, string displayName) =>
        (await agent.GetJsonAsync<List<PersonRef>>("/api/agents")).Single(a => a.DisplayName == displayName).Id;

    private static async Task<TicketDetail> RaiseAsync(HttpClient client, string title, Urgency urgency = Urgency.Medium)
    {
        var category = await CategoryIdAsync(client, "Software");
        var response = await client.PostJsonAsync("/api/tickets",
            new CreateTicketRequest(title, "Steps to reproduce: open it and watch it fail.", category, urgency));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    private async Task<string> CreateStaffUserAsync()
    {
        var email = $"staff-{Guid.NewGuid():N}@ticketline.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, DisplayName = "Sam Okafor", Department = "HR" };
        var created = await users.CreateAsync(user, TestUsers.Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        var inRole = await users.AddToRoleAsync(user, Roles.Staff);
        Assert.True(inRole.Succeeded, string.Join("; ", inRole.Errors.Select(e => e.Description)));
        return email;
    }
}
