using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests;

/// <summary>
/// A staff reply reopens a Pending ticket in the same save as the comment. If someone else changes the
/// ticket at that exact moment, the save hits a version conflict and the endpoint reloads and tries again.
/// These tests force that race by changing the ticket from a second connection just before the save.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CommentReopenRetryTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task The_reply_is_saved_once_when_the_ticket_changes_at_the_same_moment()
    {
        // A no-op UPDATE still gives the row a new xmin, so the endpoint's save conflicts once.
        var race = new ChangeTicketDuringReopen("UPDATE tickets SET updated_at = updated_at WHERE id = @id");
        await using var app = WithRace(race);
        using var staff = await app.SignInAsync(TestUsers.Staff);
        using var agent = await app.SignInAsync(TestUsers.Agent);
        var ticket = await agent.MoveAsync(await staff.RaiseAsync($"Race reopen {Token()}"), TicketStatus.Pending);

        var reply = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Here's the info."));

        Assert.Equal(1, race.Fired);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        Assert.Equal(TicketStatus.Open, (await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}")).Status);
        var thread = await agent.GetJsonAsync<List<CommentResponse>>($"/api/tickets/{ticket.Id}/comments");
        Assert.Equal(["Here's the info."], thread.Select(c => c.Body));
    }

    [Fact]
    public async Task A_reply_to_a_ticket_closed_at_the_same_moment_is_refused()
    {
        var race = new ChangeTicketDuringReopen(
            "UPDATE tickets SET status = 'Closed', closed_at = now(), resolution = 'Closed meanwhile.' WHERE id = @id");
        await using var app = WithRace(race);
        using var staff = await app.SignInAsync(TestUsers.Staff);
        using var agent = await app.SignInAsync(TestUsers.Agent);
        var ticket = await agent.MoveAsync(await staff.RaiseAsync($"Race close {Token()}"), TicketStatus.Pending);

        var reply = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Too late?"));

        Assert.Equal(1, race.Fired);
        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Equal(TicketStatus.Closed, (await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}")).Status);
        Assert.Empty(await agent.GetJsonAsync<List<CommentResponse>>($"/api/tickets/{ticket.Id}/comments"));
    }

    /// <summary>The same app and database, with the race interceptor added to every DbContext.</summary>
    private WebApplicationFactory<Program> WithRace(ChangeTicketDuringReopen race) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<TicketlineDbContext>(options => options.AddInterceptors(race))));

    /// <summary>
    /// Just before the first save that both adds a comment and changes a ticket (a staff reply reopening it),
    /// runs <c>sql</c> against that ticket on a separate connection. Fires once.
    /// </summary>
    private sealed class ChangeTicketDuringReopen(string sql) : SaveChangesInterceptor
    {
        private int _fired;

        public int Fired => _fired;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var context = eventData.Context!;
            var reopening = context.ChangeTracker.Entries<Ticket>().FirstOrDefault(e => e.State == EntityState.Modified);
            var addingComment = context.ChangeTracker.Entries<TicketComment>().Any(e => e.State == EntityState.Added);

            if (reopening is not null && addingComment && Interlocked.Exchange(ref _fired, 1) == 0)
            {
                await using var connection = new NpgsqlConnection(context.Database.GetConnectionString());
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand(sql, connection);
                command.Parameters.AddWithValue("id", reopening.Entity.Id);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
