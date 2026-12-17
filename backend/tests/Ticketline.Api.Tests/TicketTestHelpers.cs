using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests;

/// <summary>Small helpers shared by the newer ticket test classes.</summary>
public static class TicketTestHelpers
{
    public static string Token() => Guid.NewGuid().ToString("N")[..12];

    public static async Task<HttpClient> SignInAsync(this WebApplicationFactory<Program> factory, string email)
    {
        var client = factory.CreateClient();
        var response = await client.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    public static async Task<int> CategoryIdAsync(this HttpClient client, string name) =>
        (await client.GetJsonAsync<List<CategoryResponse>>("/api/categories")).Single(c => c.Name == name).Id;

    public static async Task<TicketDetail> RaiseAsync(
        this HttpClient client, string title, Urgency urgency = Urgency.Medium, string? description = null)
    {
        var category = await client.CategoryIdAsync("Software");
        var response = await client.PostJsonAsync("/api/tickets",
            new CreateTicketRequest(title, description ?? "Steps to reproduce: open it and watch it fail.", category, urgency));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    public static async Task<TicketDetail> MoveAsync(
        this HttpClient client, TicketDetail ticket, TicketStatus status, string? resolution = null)
    {
        var response = await client.PostJsonAsync($"/api/tickets/{ticket.Id}/status",
            new ChangeStatusRequest(ticket.Version, status, resolution));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    public static async Task<PagedResult<TicketSummary>> ListAsync(this HttpClient client, string query) =>
        await client.GetJsonAsync<PagedResult<TicketSummary>>($"/api/tickets?{query}");

    /// <summary>Runs the auto-close for just these tickets, as if the clock read <paramref name="now"/>.</summary>
    public static async Task<int> CloseStaleResolvedAsync(
        this WebApplicationFactory<Program> factory, DateTimeOffset now, params int[] ticketIds)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var sla = scope.ServiceProvider.GetRequiredService<Ticketline.Api.Sla.SlaService>();
        var live = scope.ServiceProvider.GetRequiredService<Ticketline.Api.Live.LiveNotifier>();
        return await TicketMaintenance.CloseStaleResolvedTicketsAsync(db, sla, now, onlyTicketIds: ticketIds, live: live);
    }
}
