using Ticketline.Api.Tickets;
using static Ticketline.Api.Tickets.TicketStatus;

namespace Ticketline.Api.Tests;

public sealed class TicketWorkflowTests
{
    private const bool Agent = true, StaffMember = false;

    [Theory]
    [InlineData(New)]
    [InlineData(Open)]
    [InlineData(Pending)]
    [InlineData(Resolved)]
    [InlineData(Closed)]
    public void Nothing_moves_out_of_Closed(TicketStatus to)
    {
        Assert.Equal(StatusChangeError.NotAllowedFromCurrentStatus, TicketWorkflow.Check(Closed, to, Agent, "note"));
    }

    [Theory]
    [InlineData(Open)]
    [InlineData(Pending)]
    [InlineData(Resolved)]
    public void Staying_in_the_same_status_is_not_a_move(TicketStatus status)
    {
        Assert.Equal(StatusChangeError.NotAllowedFromCurrentStatus, TicketWorkflow.Check(status, status, Agent, "note"));
    }

    [Theory]
    [InlineData(Resolved, Open)]   // the fix didn't work
    [InlineData(Resolved, Closed)] // confirms the fix
    [InlineData(New, Closed)]      // withdraws the ticket
    [InlineData(Open, Closed)]
    [InlineData(Pending, Closed)]
    public void Staff_can_reopen_confirm_or_withdraw_without_a_note(TicketStatus from, TicketStatus to)
    {
        Assert.Equal(StatusChangeError.None, TicketWorkflow.Check(from, to, StaffMember, resolution: null));
    }

    [Theory]
    [InlineData(New, Open)]
    [InlineData(Open, Pending)]
    [InlineData(Open, Resolved)]
    [InlineData(Pending, Open)]
    public void Staff_cannot_work_tickets(TicketStatus from, TicketStatus to)
    {
        Assert.Equal(StatusChangeError.NotAllowedForRole, TicketWorkflow.Check(from, to, StaffMember, "note"));
    }

    [Theory]
    [InlineData(Open, Resolved, null)]
    [InlineData(Open, Resolved, "   ")]
    [InlineData(New, Resolved, null)]
    [InlineData(Open, Closed, null)]
    [InlineData(Pending, Closed, "")]
    public void Agents_need_a_note_to_resolve_or_to_close_without_resolving(TicketStatus from, TicketStatus to, string? note)
    {
        Assert.Equal(StatusChangeError.ResolutionRequired, TicketWorkflow.Check(from, to, Agent, note));
    }

    [Theory]
    [InlineData(New, Open)]
    [InlineData(Open, Pending)]
    [InlineData(Pending, Open)]
    [InlineData(Resolved, Closed)]
    [InlineData(Resolved, Open)]
    public void Agents_can_make_other_moves_without_a_note(TicketStatus from, TicketStatus to)
    {
        Assert.Equal(StatusChangeError.None, TicketWorkflow.Check(from, to, Agent, resolution: null));
    }

    [Fact]
    public void Agents_can_resolve_with_a_note()
    {
        Assert.Equal(StatusChangeError.None, TicketWorkflow.Check(Open, Resolved, Agent, "Replaced the toner."));
    }
}
