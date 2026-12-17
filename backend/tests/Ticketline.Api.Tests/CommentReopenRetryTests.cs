using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Ticketline.Api.Data;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests;

/// <summary>
/// A staff reply reopens a Pending ticket in the same save as the comment. If someone else changes the
/// ticket at that exact moment, the save hits a version conflict and the endpoint reloads and tries again.
/// These tests force that race by changing the ticket from a second connection just before the endpoint locks
/// the ticket row (which it does before moving the SLA clocks). Any later change would have to wait for that lock,
/// so this is the last moment another writer can get in.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CommentReopenRetryTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task The_reply_is_saved_once_when_the_ticket_changes_at_the_same_moment()
    {
        // A no-op UPDATE still gives the row a new xmin, so the endpoint's save conflicts once.
        var race = new ChangeTicketBeforeLock("UPDATE tickets SET updated_at = updated_at WHERE id = @id");
        await using var app = WithRace(race);
        using var staff = await app.SignInAsync(TestUsers.Staff);
        using var agent = await app.SignInAsync(TestUsers.Agent);
        var ticket = await agent.MoveAsync(await staff.RaiseAsync($"Race reopen {Token()}"), TicketStatus.Pending);

        race.Arm();
        var reply = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Here's the info."));

        Assert.Equal(1, race.Fired);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        var reopened = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");
        Assert.Equal(TicketStatus.Open, reopened.Status);
        Assert.Equal(SlaState.Running, reopened.Sla.Resolution!.State);
        var thread = await agent.GetJsonAsync<List<CommentResponse>>($"/api/tickets/{ticket.Id}/comments");
        Assert.Equal(["Here's the info."], thread.Select(c => c.Body));
    }

    [Fact]
    public async Task A_reply_to_a_ticket_closed_at_the_same_moment_is_refused()
    {
        var race = new ChangeTicketBeforeLock(
            "UPDATE tickets SET status = 'Closed', closed_at = now(), resolution = 'Closed meanwhile.' WHERE id = @id");
        await using var app = WithRace(race);
        using var staff = await app.SignInAsync(TestUsers.Staff);
        using var agent = await app.SignInAsync(TestUsers.Agent);
        var ticket = await agent.MoveAsync(await staff.RaiseAsync($"Race close {Token()}"), TicketStatus.Pending);

        race.Arm();
        var reply = await staff.PostJsonAsync($"/api/tickets/{ticket.Id}/comments", new CreateCommentRequest("Too late?"));

        Assert.Equal(1, race.Fired);
        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        var closed = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");
        Assert.Equal(TicketStatus.Closed, closed.Status);
        // The resume that came with the refused reply was rolled back: the clock stayed paused, and Closed freezes it.
        Assert.Equal(SlaState.Stopped, closed.Sla.Resolution!.State);
        Assert.Empty(await agent.GetJsonAsync<List<CommentResponse>>($"/api/tickets/{ticket.Id}/comments"));
    }

    /// <summary>The same app and database, with the race interceptor added to every DbContext.</summary>
    private WebApplicationFactory<Program> WithRace(ChangeTicketBeforeLock race) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<TicketlineDbContext>(options => options.AddInterceptors(race))));

    /// <summary>
    /// Once armed, just before the next command that locks a ticket row (<c>SELECT … FROM tickets … FOR UPDATE</c>),
    /// runs <c>sql</c> against that ticket on a separate connection. Fires once.
    /// </summary>
    private sealed class ChangeTicketBeforeLock(string sql) : DbCommandInterceptor
    {
        private int _armed;
        private int _fired;

        public int Fired => _fired;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM tickets WHERE id", StringComparison.Ordinal)
                && command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal)
                && Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Interlocked.Increment(ref _fired);
                await using var connection = new NpgsqlConnection(eventData.Context!.Database.GetConnectionString());
                await connection.OpenAsync(cancellationToken);
                await using var race = new NpgsqlCommand(sql, connection);
                race.Parameters.AddWithValue("id", command.Parameters[0].Value!);
                await race.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
