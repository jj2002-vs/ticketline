using System.Net;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class CommentEndpointTests(PostgresApiFactory factory)
{
    // ---------- Posting and seeing comments ----------

    [Fact]
    public async Task Staff_can_comment_on_their_own_ticket()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Printer jam {Token()}");

        var response = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new CreateCommentRequest("It's jammed again."));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var comment = await response.ReadJsonAsync<CommentResponse>();
        Assert.Equal($"{CommentsUrl(ticket.Id)}/{comment.Id}", response.Headers.Location?.ToString());
        Assert.Equal("It's jammed again.", comment.Body);
        Assert.Equal("Priya Shah", comment.Author.DisplayName);
        Assert.False(comment.FromSupport);
        Assert.False(comment.IsInternal);
        Assert.True(comment.CanEdit);
        Assert.True(comment.CanDelete);

        var thread = await staff.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id));
        Assert.Equal([comment.Id], thread.Select(c => c.Id));
    }

    [Fact]
    public async Task Staff_cannot_see_or_comment_on_someone_elses_ticket()
    {
        using var agent = await SignInAsync(TestUsers.Agent);
        using var staff = await SignInAsync(TestUsers.Staff);
        var agentsOwnTicket = await RaiseAsync(agent, $"Agent's own laptop {Token()}");

        var list = await staff.GetAsync(CommentsUrl(agentsOwnTicket.Id));
        var post = await staff.PostJsonAsync(CommentsUrl(agentsOwnTicket.Id), new CreateCommentRequest("Hello?"));

        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public async Task Comments_on_a_ticket_that_does_not_exist_are_404()
    {
        using var agent = await SignInAsync(TestUsers.Agent);

        var response = await agent.GetAsync(CommentsUrl(int.MaxValue));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Comments_are_listed_oldest_first()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Ordering {Token()}");

        var first = await PostCommentAsync(staff, ticket.Id, "first");
        var second = await PostCommentAsync(agent, ticket.Id, "second");
        var third = await PostCommentAsync(staff, ticket.Id, "third");

        var thread = await agent.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id));
        Assert.Equal([first.Id, second.Id, third.Id], thread.Select(c => c.Id));
        Assert.Equal(["first", "second", "third"], thread.Select(c => c.Body));
        Assert.True(thread[1].FromSupport);
    }

    // ---------- Internal notes ----------

    [Fact]
    public async Task Staff_cannot_post_internal_notes()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Sneaky note {Token()}");

        var response = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new CreateCommentRequest("Secret", IsInternal: true));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Internal_notes_are_visible_to_agents_but_not_staff()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"VPN drops {Token()}");

        var note = await PostCommentAsync(agent, ticket.Id, "Probably the old VPN client.", isInternal: true);
        var reply = await PostCommentAsync(agent, ticket.Id, "Could you try reconnecting?");

        var staffView = await staff.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id));
        var agentView = await agent.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id));

        Assert.Equal([reply.Id], staffView.Select(c => c.Id));
        Assert.Equal([note.Id, reply.Id], agentView.Select(c => c.Id));
        Assert.True(agentView[0].IsInternal);
        Assert.True(agentView[0].FromSupport);
    }

    [Fact]
    public async Task Staff_cannot_edit_or_delete_an_internal_note()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Hidden note {Token()}");
        var note = await PostCommentAsync(agent, ticket.Id, "Internal only", isInternal: true);

        var edit = await staff.PatchJsonAsync(CommentUrl(ticket.Id, note.Id), new EditCommentRequest("Changed"));
        var delete = await staff.DeleteAsync(CommentUrl(ticket.Id, note.Id));

        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
    }

    // ---------- Replies and ticket status ----------

    [Fact]
    public async Task A_staff_reply_reopens_a_pending_ticket()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Waiting on Priya {Token()}");
        await ChangeStatusAsync(agent, ticket.Id, TicketStatus.Pending);

        await PostCommentAsync(staff, ticket.Id, "Here's the screenshot you asked for.");

        var after = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");
        Assert.Equal(TicketStatus.Open, after.Status);
    }

    [Fact]
    public async Task An_agent_reply_leaves_a_pending_ticket_pending()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Still waiting {Token()}");
        await ChangeStatusAsync(agent, ticket.Id, TicketStatus.Pending);

        await PostCommentAsync(agent, ticket.Id, "Just checking in, any update?");
        await PostCommentAsync(agent, ticket.Id, "Note to self: chase on Friday.", isInternal: true);

        var after = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");
        Assert.Equal(TicketStatus.Pending, after.Status);
    }

    [Fact]
    public async Task A_staff_reply_does_not_change_an_open_or_new_ticket()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var newTicket = await RaiseAsync(staff, $"Brand new {Token()}");
        var openTicket = await RaiseAsync(staff, $"Being worked {Token()}");
        await ChangeStatusAsync(agent, openTicket.Id, TicketStatus.Open);

        await PostCommentAsync(staff, newTicket.Id, "Any news?");
        await PostCommentAsync(staff, openTicket.Id, "Any news?");

        Assert.Equal(TicketStatus.New, (await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{newTicket.Id}")).Status);
        Assert.Equal(TicketStatus.Open, (await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{openTicket.Id}")).Status);
    }

    [Fact]
    public async Task Plain_comments_do_not_change_the_ticket_version()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"No conflicts {Token()}");
        var before = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticket.Id}");

        await PostCommentAsync(staff, ticket.Id, "Adding some detail while you look.");
        await PostCommentAsync(agent, ticket.Id, "Looks like the driver.", isInternal: true);
        var edit = await agent.PatchJsonAsync($"/api/tickets/{ticket.Id}",
            new UpdateTicketRequest(before.Version, Impact: Impact.Medium));

        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
    }

    // ---------- Closed tickets ----------

    [Fact]
    public async Task Closed_tickets_take_no_new_comments_and_existing_ones_are_frozen()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        var ticket = await RaiseAsync(staff, $"Done and dusted {Token()}");
        var comment = await PostCommentAsync(staff, ticket.Id, "Before closing");
        await ChangeStatusAsync(agent, ticket.Id, TicketStatus.Closed, "Duplicate of another ticket.");

        var post = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new CreateCommentRequest("After closing"));
        var edit = await staff.PatchJsonAsync(CommentUrl(ticket.Id, comment.Id), new EditCommentRequest("Changed"));
        var delete = await staff.DeleteAsync(CommentUrl(ticket.Id, comment.Id));
        var thread = await staff.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id));

        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        var frozen = Assert.Single(thread);
        Assert.Equal("Before closing", frozen.Body);
        Assert.False(frozen.CanEdit);
        Assert.False(frozen.CanDelete);
    }

    // ---------- Validation ----------

    [Fact]
    public async Task A_comment_needs_a_body_within_the_limit()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Body rules {Token()}");

        var empty = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new CreateCommentRequest(""));
        var blank = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new CreateCommentRequest("   "));
        var missing = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new { isInternal = false });
        var tooLong = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new CreateCommentRequest(new string('x', 5001)));
        var longest = await staff.PostJsonAsync(CommentsUrl(ticket.Id), new CreateCommentRequest(new string('x', 5000)));

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.Created, longest.StatusCode);
    }

    // ---------- Editing ----------

    [Fact]
    public async Task Authors_can_edit_their_comments()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Typo fix {Token()}");
        var comment = await PostCommentAsync(staff, ticket.Id, "It brokr");
        Assert.Null(comment.EditedAt);

        var response = await staff.PatchJsonAsync(CommentUrl(ticket.Id, comment.Id), new EditCommentRequest("  It broke  "));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var edited = await response.ReadJsonAsync<CommentResponse>();
        Assert.Equal("It broke", edited.Body);
        Assert.NotNull(edited.EditedAt);
        Assert.Equal(comment.CreatedAt, edited.CreatedAt);
    }

    [Fact]
    public async Task Only_the_author_can_edit_a_comment()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        using var admin = await SignInAsync(TestUsers.Admin);
        var ticket = await RaiseAsync(staff, $"Hands off {Token()}");
        var comment = await PostCommentAsync(staff, ticket.Id, "My words");

        var byAgent = await agent.PatchJsonAsync(CommentUrl(ticket.Id, comment.Id), new EditCommentRequest("Agent's words"));
        var byAdmin = await admin.PatchJsonAsync(CommentUrl(ticket.Id, comment.Id), new EditCommentRequest("Admin's words"));

        Assert.Equal(HttpStatusCode.Forbidden, byAgent.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, byAdmin.StatusCode);

        var agentView = Assert.Single(await agent.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id)));
        Assert.Equal("My words", agentView.Body);
        Assert.False(agentView.CanEdit);
        Assert.False(agentView.CanDelete);
    }

    [Fact]
    public async Task Edits_need_a_valid_body()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Bad edit {Token()}");
        var comment = await PostCommentAsync(staff, ticket.Id, "Original");

        var response = await staff.PatchJsonAsync(CommentUrl(ticket.Id, comment.Id), new EditCommentRequest(" "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- Deleting ----------

    [Fact]
    public async Task Agents_cannot_delete_other_peoples_comments_but_admins_can()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        using var agent = await SignInAsync(TestUsers.Agent);
        using var admin = await SignInAsync(TestUsers.Admin);
        var ticket = await RaiseAsync(staff, $"Moderation {Token()}");
        var comment = await PostCommentAsync(staff, ticket.Id, "Please remove me");

        var byAgent = await agent.DeleteAsync(CommentUrl(ticket.Id, comment.Id));
        var adminView = Assert.Single(await admin.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id)));
        var byAdmin = await admin.DeleteAsync(CommentUrl(ticket.Id, comment.Id));

        Assert.Equal(HttpStatusCode.Forbidden, byAgent.StatusCode);
        Assert.False(adminView.CanEdit);
        Assert.True(adminView.CanDelete);
        Assert.Equal(HttpStatusCode.NoContent, byAdmin.StatusCode);
    }

    [Fact]
    public async Task A_deleted_comment_stays_in_the_thread_without_its_text()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var ticket = await RaiseAsync(staff, $"Oops {Token()}");
        var keep = await PostCommentAsync(staff, ticket.Id, "Keep me");
        var remove = await PostCommentAsync(staff, ticket.Id, "Wrong ticket, sorry");

        var delete = await staff.DeleteAsync(CommentUrl(ticket.Id, remove.Id));
        var thread = await staff.GetJsonAsync<List<CommentResponse>>(CommentsUrl(ticket.Id));
        var deleteAgain = await staff.DeleteAsync(CommentUrl(ticket.Id, remove.Id));
        var editDeleted = await staff.PatchJsonAsync(CommentUrl(ticket.Id, remove.Id), new EditCommentRequest("Back"));

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal([keep.Id, remove.Id], thread.Select(c => c.Id));
        var deleted = thread[1];
        Assert.True(deleted.IsDeleted);
        Assert.Null(deleted.Body);
        Assert.False(deleted.CanEdit);
        Assert.False(deleted.CanDelete);
        Assert.Equal(HttpStatusCode.BadRequest, deleteAgain.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, editDeleted.StatusCode);
    }

    [Fact]
    public async Task A_comment_id_from_another_ticket_is_404()
    {
        using var staff = await SignInAsync(TestUsers.Staff);
        var first = await RaiseAsync(staff, $"First {Token()}");
        var second = await RaiseAsync(staff, $"Second {Token()}");
        var comment = await PostCommentAsync(staff, first.Id, "On the first ticket");

        var edit = await staff.PatchJsonAsync(CommentUrl(second.Id, comment.Id), new EditCommentRequest("Moved?"));
        var delete = await staff.DeleteAsync(CommentUrl(second.Id, comment.Id));

        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
    }

    // ---------- Helpers ----------

    private static string CommentsUrl(int ticketId) => $"/api/tickets/{ticketId}/comments";

    private static string CommentUrl(int ticketId, long commentId) => $"{CommentsUrl(ticketId)}/{commentId}";

    private static string Token() => Guid.NewGuid().ToString("N")[..12];

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = factory.CreateClient();
        var response = await client.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<TicketDetail> RaiseAsync(HttpClient client, string title)
    {
        var categories = await client.GetJsonAsync<List<CategoryResponse>>("/api/categories");
        var response = await client.PostJsonAsync("/api/tickets",
            new CreateTicketRequest(title, "It stopped working this morning.", categories.First().Id, Urgency.Medium));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync<TicketDetail>();
    }

    private static async Task<CommentResponse> PostCommentAsync(
        HttpClient client, int ticketId, string body, bool isInternal = false)
    {
        var response = await client.PostJsonAsync(CommentsUrl(ticketId), new CreateCommentRequest(body, isInternal));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync<CommentResponse>();
    }

    private static async Task ChangeStatusAsync(
        HttpClient agent, int ticketId, TicketStatus status, string? resolution = null)
    {
        var current = await agent.GetJsonAsync<TicketDetail>($"/api/tickets/{ticketId}");
        var response = await agent.PostJsonAsync($"/api/tickets/{ticketId}/status",
            new ChangeStatusRequest(current.Version, status, resolution));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
