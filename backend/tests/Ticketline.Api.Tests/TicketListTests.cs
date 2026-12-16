using System.Net;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests;

/// <summary>Searching, paging and sorting the ticket list.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TicketListTests(PostgresApiFactory factory)
{
    // ---------- Search treats %, _ and \ as plain characters ----------

    [Theory]
    [InlineData("Quota at 100%", "Quota at 1000", "100%")]
    [InlineData("Rename report_final", "Rename reportXfinal", "report_final")]
    [InlineData(@"Can't open C:\temp", "Can't open C:temp", @"C:\temp")]
    public async Task Search_matches_wildcard_characters_literally(string wanted, string lookalike, string term)
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        var token = Token();
        var match = await staff.RaiseAsync($"{wanted} {token}");
        await staff.RaiseAsync($"{lookalike} {token}");

        var found = await staff.ListAsync($"search={Uri.EscapeDataString($"{term} {token}")}");

        Assert.Equal([match.Id], found.Items.Select(t => t.Id));
    }

    // ---------- Paging limits ----------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10_001)]
    [InlineData(21_474_838)] // used to overflow (page - 1) * pageSize into a negative OFFSET and a 500
    public async Task Out_of_range_pages_are_rejected(int page)
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var response = await agent.GetAsync($"/api/tickets?page={page}&pageSize=100");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(1000, 100)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    public async Task Page_size_is_kept_between_1_and_100(int asked, int expected)
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var result = await agent.ListAsync($"pageSize={asked}");

        Assert.Equal(expected, result.PageSize);
        Assert.True(result.Items.Count <= expected);
    }

    [Fact]
    public async Task The_last_page_is_still_a_page()
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var response = await agent.GetAsync("/api/tickets?page=10000&pageSize=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---------- Sorting ----------

    [Fact]
    public async Task Priority_sort_puts_the_most_urgent_first_and_breaks_ties_by_age()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var token = Token();
        var planning = await staff.RaiseAsync($"Sort low {token}", Urgency.Low);      // Low × Low = P5
        var firstMedium = await staff.RaiseAsync($"Sort high A {token}", Urgency.High); // Low × High = P3
        var secondMedium = await staff.RaiseAsync($"Sort high B {token}", Urgency.High);

        var sorted = await agent.ListAsync($"search={token}&sort=priority");

        Assert.Equal([firstMedium.Id, secondMedium.Id, planning.Id], sorted.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task Priority_sort_is_stable_across_pages()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var token = Token();
        var raised = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            raised.Add((await staff.RaiseAsync($"Same priority {i} {token}", Urgency.Medium)).Id);
        }

        var pages = new List<int>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await agent.ListAsync($"search={token}&sort=priority&pageSize=2&page={page}");
            pages.AddRange(result.Items.Select(t => t.Id));
        }

        Assert.Equal(raised, pages); // every ticket once, oldest first among equals
    }

    [Fact]
    public async Task Recently_updated_counts_new_comments_as_activity()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var token = Token();
        var older = await staff.RaiseAsync($"Activity older {token}");
        var newer = await staff.RaiseAsync($"Activity newer {token}");

        var reply = await staff.PostJsonAsync($"/api/tickets/{older.Id}/comments", new CreateCommentRequest("Any news?"));
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        var comment = await reply.ReadJsonAsync<CommentResponse>();

        var sorted = await agent.ListAsync($"search={token}&sort=updated");

        Assert.Equal([older.Id, newer.Id], sorted.Items.Select(t => t.Id));
        var olderRow = sorted.Items.Single(t => t.Id == older.Id);
        Assert.Equal(comment.CreatedAt, olderRow.LastActivityAt);
        Assert.Equal(older.UpdatedAt, olderRow.UpdatedAt); // the comment didn't touch the ticket itself
        var newerRow = sorted.Items.Single(t => t.Id == newer.Id);
        Assert.Equal(newerRow.UpdatedAt, newerRow.LastActivityAt);
    }

    [Fact]
    public async Task Internal_notes_are_not_activity_in_staff_lists()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var token = Token();
        var first = await staff.RaiseAsync($"Notes first {token}");
        var second = await staff.RaiseAsync($"Notes second {token}");
        await staff.PostJsonAsync($"/api/tickets/{first.Id}/comments", new CreateCommentRequest("Still waiting."));
        var note = await agent.PostJsonAsync($"/api/tickets/{second.Id}/comments",
            new CreateCommentRequest("Checked the logs.", IsInternal: true));
        Assert.Equal(HttpStatusCode.Created, note.StatusCode);

        var agentView = await agent.ListAsync($"search={token}&sort=updated");
        var staffView = await staff.ListAsync($"search={token}&sort=updated");

        Assert.Equal([second.Id, first.Id], agentView.Items.Select(t => t.Id));
        Assert.Equal([first.Id, second.Id], staffView.Items.Select(t => t.Id));
        var secondForStaff = staffView.Items.Single(t => t.Id == second.Id);
        Assert.Equal(secondForStaff.UpdatedAt, secondForStaff.LastActivityAt); // the note's time isn't revealed
    }
}
