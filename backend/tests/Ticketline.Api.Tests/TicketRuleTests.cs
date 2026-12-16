using System.Net;
using Microsoft.AspNetCore.Mvc;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests;

/// <summary>Rules found in review: who writes resolutions, closed tickets, unsafe text and auto-close.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TicketRuleTests(PostgresApiFactory factory)
{
    // ---------- Only agents write the resolution ----------

    [Fact]
    public async Task Confirming_a_fix_keeps_the_agents_resolution()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var ticket = await staff.RaiseAsync($"Charger {Token()}");
        var resolved = await agent.MoveAsync(ticket, TicketStatus.Resolved, "Replaced the charger.");

        var closed = await staff.MoveAsync(resolved, TicketStatus.Closed, resolution: "IT did nothing");

        Assert.Equal(TicketStatus.Closed, closed.Status);
        Assert.Equal("Replaced the charger.", closed.Resolution);
    }

    [Fact]
    public async Task A_withdrawal_always_gets_the_standard_note()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var ticket = await staff.RaiseAsync($"Went away {Token()}");

        var withdrawn = await staff.MoveAsync(ticket, TicketStatus.Closed, resolution: "Official: fixed by IT");

        Assert.Equal("Withdrawn by the requester.", withdrawn.Resolution);
    }

    // ---------- Closed is final ----------

    [Fact]
    public async Task Closed_tickets_cannot_be_edited()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var ticket = await staff.RaiseAsync($"Duplicate {Token()}");
        var closed = await agent.MoveAsync(ticket, TicketStatus.Closed, "Duplicate of another ticket.");

        var edit = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}",
            new UpdateTicketRequest(closed.Version, Impact: Impact.High));

        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        var unchanged = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");
        Assert.Equal(Impact.Low, unchanged.Impact);
    }

    // ---------- Text people type ----------

    [Theory]
    [InlineData("title")]
    [InlineData("description")]
    [InlineData("location")]
    public async Task Control_characters_are_rejected(string field)
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var software = await staff.CategoryIdAsync("Software");
        var title = $"Odd text {Token()}";
        var description = "Details";
        string? location = null;
        switch (field)
        {
            case "title": title += "\u0000"; break;
            case "description": description += "\u0007"; break;
            case "location": location = "Room\u001b 2"; break;
        }

        var response = await staff.PostJsonAsync("/api/tickets",
            new CreateTicketRequest(title, description, software, Urgency.Low, Location: location));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadJsonAsync<ValidationProblemDetails>();
        Assert.Contains(field, problem.Errors.Keys);
    }

    [Fact]
    public async Task Line_breaks_and_tabs_are_fine()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);

        var ticket = await staff.RaiseAsync($"Multi-line {Token()}", description: "Line one\r\nLine two\n\tIndented");

        Assert.Equal("Line one\r\nLine two\n\tIndented", ticket.Description);
    }

    [Fact]
    public async Task Control_characters_in_comments_and_resolutions_are_rejected()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var ticket = await staff.RaiseAsync($"Odd comment {Token()}");

        var comment = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Hello\u0000"));
        var resolve = await agent.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version, TicketStatus.Resolved, "Fixed\u0000"));

        Assert.Equal(HttpStatusCode.BadRequest, comment.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, resolve.StatusCode);
    }

    // ---------- Auto-close ----------

    [Fact]
    public async Task A_reopened_ticket_is_not_auto_closed()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var ticket = await staff.RaiseAsync($"Came back {Token()}");
        var resolved = await agent.MoveAsync(ticket, TicketStatus.Resolved, "Restarted the service.");
        await staff.MoveAsync(resolved, TicketStatus.Open);

        var closed = await factory.CloseStaleResolvedAsync(DateTimeOffset.UtcNow.AddDays(8), ticket.Id);

        Assert.Equal(0, closed);
        var current = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");
        Assert.Equal(TicketStatus.Open, current.Status);
        Assert.Null(current.ResolvedAt);
    }

    [Fact]
    public async Task Auto_close_only_touches_the_tickets_it_is_given()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var mine = await agent.MoveAsync(await staff.RaiseAsync($"Mine {Token()}"), TicketStatus.Resolved, "Done.");
        var other = await agent.MoveAsync(await staff.RaiseAsync($"Other {Token()}"), TicketStatus.Resolved, "Done.");

        var closed = await factory.CloseStaleResolvedAsync(DateTimeOffset.UtcNow.AddDays(8), mine.Id);

        Assert.Equal(1, closed);
        Assert.Equal(TicketStatus.Closed, (await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{mine.Id}")).Status);
        Assert.Equal(TicketStatus.Resolved, (await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{other.Id}")).Status);
    }
}
