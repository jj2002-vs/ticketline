using Ticketline.Api.Sla.Rules;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.Sla.Rules.RulesTestTime;

namespace Ticketline.Api.Tests.Sla.Rules;

/// <summary>Which clock actions each ticket event causes, and whole ticket lifecycles played through both clocks.</summary>
public sealed class SlaTransitionsTests
{
    private const ClockAction None = ClockAction.None;

    // ---- The mapping ----

    [Fact]
    public void Ticket_created_starts_both_clocks() =>
        Assert.Equal(new ClockActions(ClockAction.Start, ClockAction.Start), SlaTransitions.For(SlaEvent.TicketCreated));

    [Fact]
    public void Public_agent_reply_meets_first_response_only() =>
        Assert.Equal(new ClockActions(ClockAction.Meet, None), SlaTransitions.For(SlaEvent.PublicAgentReply));

    [Fact]
    public void Internal_notes_and_staff_replies_dont_touch_the_clocks()
    {
        Assert.Equal(ClockActions.Nothing, SlaTransitions.For(SlaEvent.InternalNote));
        Assert.Equal(ClockActions.Nothing, SlaTransitions.For(SlaEvent.StaffReply));
    }

    [Fact]
    public void Priority_change_swaps_both_targets() =>
        Assert.Equal(
            new ClockActions(ClockAction.ChangeTarget, ClockAction.ChangeTarget),
            SlaTransitions.For(SlaEvent.PriorityChanged));

    [Theory]
    [InlineData(TicketStatus.New, TicketStatus.Pending, None, ClockAction.Pause)]
    [InlineData(TicketStatus.Open, TicketStatus.Pending, None, ClockAction.Pause)]
    [InlineData(TicketStatus.Pending, TicketStatus.Open, None, ClockAction.Resume)]
    [InlineData(TicketStatus.New, TicketStatus.Resolved, ClockAction.Stop, ClockAction.Meet)]
    [InlineData(TicketStatus.Open, TicketStatus.Resolved, ClockAction.Stop, ClockAction.Meet)]
    [InlineData(TicketStatus.Pending, TicketStatus.Resolved, ClockAction.Stop, ClockAction.Meet)]
    [InlineData(TicketStatus.Resolved, TicketStatus.Open, ClockAction.Resume, ClockAction.Reopen)]
    [InlineData(TicketStatus.New, TicketStatus.Closed, ClockAction.Stop, ClockAction.Stop)]
    [InlineData(TicketStatus.Open, TicketStatus.Closed, ClockAction.Stop, ClockAction.Stop)]
    [InlineData(TicketStatus.Pending, TicketStatus.Closed, ClockAction.Stop, ClockAction.Stop)]
    [InlineData(TicketStatus.Resolved, TicketStatus.Closed, ClockAction.Stop, ClockAction.Stop)]
    [InlineData(TicketStatus.New, TicketStatus.Open, None, None)]
    public void Status_changes(TicketStatus from, TicketStatus to, ClockAction firstResponse, ClockAction resolution) =>
        Assert.Equal(new ClockActions(firstResponse, resolution), SlaTransitions.For(SlaEvent.StatusChanged(from, to)));

    [Fact]
    public void Shortcut_events_match_their_status_changes()
    {
        Assert.Equal(SlaEvent.StatusChanged(TicketStatus.Resolved, TicketStatus.Open), SlaEvent.Reopened);
        Assert.Equal(SlaEvent.StatusChanged(TicketStatus.Open, TicketStatus.Closed), SlaEvent.Closed(TicketStatus.Open));
    }

    [Theory]
    [InlineData(TicketStatus.New)]
    [InlineData(TicketStatus.Open)]
    [InlineData(TicketStatus.Pending)]
    [InlineData(TicketStatus.Resolved)]
    [InlineData(TicketStatus.Closed)]
    public void Setting_the_same_status_does_nothing(TicketStatus status) =>
        Assert.Equal(ClockActions.Nothing, SlaTransitions.For(SlaEvent.StatusChanged(status, status)));

    [Fact]
    public void A_status_change_needs_both_statuses()
    {
        Assert.Throws<ArgumentException>(() => SlaTransitions.For(new SlaEvent(SlaEventKind.StatusChanged, To: TicketStatus.Open)));
        Assert.Throws<ArgumentException>(() => SlaTransitions.For(new SlaEvent(SlaEventKind.StatusChanged, From: TicketStatus.Open)));
    }

    // ---- Applying actions ----

    private static readonly ClockTarget FirstResponseTarget = new(60, UsesBusinessHours: true, AtRiskPercent: 75);
    private static readonly ClockTarget ResolutionTarget = new(480, UsesBusinessHours: true, AtRiskPercent: 75);

    [Fact]
    public void Start_creates_a_clock_once()
    {
        var created = SlaTransitions.Apply(null, ClockAction.Start, Uk(6, 14, 9), Calendar, FirstResponseTarget);

        Assert.NotNull(created);
        Assert.Equal(Uk(6, 14, 10), created.DueAt);
        Assert.Same(created, SlaTransitions.Apply(created, ClockAction.Start, Uk(6, 14, 9, 30), Calendar, FirstResponseTarget));
    }

    [Fact]
    public void Nothing_happens_to_a_missing_clock_except_start()
    {
        foreach (var action in Enum.GetValues<ClockAction>().Where(a => a != ClockAction.Start))
        {
            Assert.Null(SlaTransitions.Apply(null, action, Uk(6, 14, 9), Calendar, FirstResponseTarget));
        }
    }

    [Fact]
    public void None_leaves_the_clock_as_it_is()
    {
        var clock = SlaClockRules.Start(60, true, 75, Uk(6, 14, 9), Calendar);

        Assert.Same(clock, SlaTransitions.Apply(clock, None, Uk(6, 14, 10), Calendar, FirstResponseTarget));
    }

    [Fact]
    public void Change_target_uses_the_new_targets_minutes()
    {
        var clock = SlaClockRules.Start(480, true, 75, Uk(6, 14, 9), Calendar);

        var changed = SlaTransitions.Apply(clock, ClockAction.ChangeTarget, Uk(6, 14, 10), Calendar, new ClockTarget(240, true, 75));

        Assert.NotNull(changed);
        Assert.Equal(240, changed.TargetMinutes);
        Assert.Equal(Uk(6, 14, 13), changed.DueAt);
    }

    // ---- Whole lifecycles ----

    private sealed class Ticket
    {
        public ClockSnapshot? FirstResponse { get; private set; }
        public ClockSnapshot? Resolution { get; private set; }

        public ClockTarget FirstResponseTarget { get; set; } = SlaTransitionsTests.FirstResponseTarget;
        public ClockTarget ResolutionTarget { get; set; } = SlaTransitionsTests.ResolutionTarget;

        public Ticket On(SlaEvent evt, DateTimeOffset at)
        {
            var actions = SlaTransitions.For(evt);
            FirstResponse = SlaTransitions.Apply(FirstResponse, actions.FirstResponse, at, Calendar, FirstResponseTarget);
            Resolution = SlaTransitions.Apply(Resolution, actions.Resolution, at, Calendar, ResolutionTarget);
            return this;
        }
    }

    [Fact]
    public void Full_lifecycle_from_a_Friday_evening_ticket()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 18, 18, 30));
        Assert.Equal(Uk(6, 21, 10), ticket.FirstResponse!.DueAt);
        Assert.Equal(Uk(6, 21, 17), ticket.Resolution!.DueAt);

        // An internal note doesn't count as a first response.
        ticket.On(SlaEvent.InternalNote, Uk(6, 21, 9, 15));
        Assert.Null(ticket.FirstResponse!.MetAt);

        // The first public reply meets first response.
        ticket.On(SlaEvent.PublicAgentReply, Uk(6, 21, 9, 40));
        Assert.Equal(Uk(6, 21, 9, 40), ticket.FirstResponse!.MetAt);
        Assert.Equal(40, ticket.FirstResponse.AccumulatedMinutes, 6);
        Assert.Null(ticket.FirstResponse.BreachedAt);
        Assert.Null(ticket.Resolution!.MetAt);

        // Waiting on the requester pauses resolution.
        ticket.On(SlaEvent.StatusChanged(TicketStatus.Open, TicketStatus.Pending), Uk(6, 21, 10));
        Assert.Null(ticket.Resolution!.RunningSince);
        Assert.Equal(60, ticket.Resolution.AccumulatedMinutes, 6);

        // A second public reply doesn't move first response: it's met once only.
        ticket.On(SlaEvent.PublicAgentReply, Uk(6, 21, 10, 30));
        Assert.Equal(Uk(6, 21, 9, 40), ticket.FirstResponse!.MetAt);

        // The requester replies the next morning and the ticket goes back to Open.
        ticket.On(SlaEvent.StaffReply, Uk(6, 22, 9)).On(SlaEvent.StatusChanged(TicketStatus.Pending, TicketStatus.Open), Uk(6, 22, 9));
        Assert.Equal(Uk(6, 22, 16), ticket.Resolution!.DueAt);

        // Resolved: resolution met with three working hours used.
        ticket.On(SlaEvent.StatusChanged(TicketStatus.Open, TicketStatus.Resolved), Uk(6, 22, 11));
        Assert.Equal(Uk(6, 22, 11), ticket.Resolution!.MetAt);
        Assert.Equal(180, ticket.Resolution.AccumulatedMinutes, 6);
        Assert.Equal(Uk(6, 21, 9, 40), ticket.FirstResponse!.MetAt);

        // Reopened: resolution resumes with those three hours kept; first response stays met.
        ticket.On(SlaEvent.Reopened, Uk(6, 23, 9));
        Assert.Null(ticket.Resolution!.MetAt);
        Assert.Equal(Uk(6, 23, 14), ticket.Resolution.DueAt);
        Assert.Equal(Uk(6, 21, 9, 40), ticket.FirstResponse!.MetAt);

        // Closed without resolving again: resolution freezes and never breaches.
        ticket.On(SlaEvent.Closed(TicketStatus.Open), Uk(6, 23, 10));
        Assert.Equal(240, ticket.Resolution!.AccumulatedMinutes, 6);
        Assert.Null(SlaClockRules.MarkBreachedIfDue(ticket.Resolution, Uk(6, 30, 9)).BreachedAt);
        Assert.Equal(ClockState.Paused, SlaClockRules.StateOf(ticket.Resolution, Uk(6, 30, 9)));
        Assert.Equal(ClockState.Met, SlaClockRules.StateOf(ticket.FirstResponse, Uk(6, 30, 9)));
    }

    [Fact]
    public void Pending_pauses_resolution_but_first_response_keeps_running()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 14, 9));

        ticket.On(SlaEvent.StatusChanged(TicketStatus.New, TicketStatus.Pending), Uk(6, 14, 9, 10));

        Assert.NotNull(ticket.FirstResponse!.RunningSince);
        Assert.Null(ticket.Resolution!.RunningSince);
        Assert.Equal(Uk(6, 14, 10), SlaClockRules.MarkBreachedIfDue(ticket.FirstResponse, Uk(6, 14, 11)).BreachedAt);
    }

    [Fact]
    public void Resolving_while_pending_meets_resolution_with_the_banked_time()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 14, 9));
        ticket.On(SlaEvent.PublicAgentReply, Uk(6, 14, 9, 20));
        ticket.On(SlaEvent.StatusChanged(TicketStatus.Open, TicketStatus.Pending), Uk(6, 14, 10));

        ticket.On(SlaEvent.StatusChanged(TicketStatus.Pending, TicketStatus.Resolved), Uk(6, 16, 15));

        Assert.Equal(Uk(6, 16, 15), ticket.Resolution!.MetAt);
        Assert.Equal(60, ticket.Resolution.AccumulatedMinutes, 6);
        Assert.Null(ticket.Resolution.BreachedAt);
    }

    [Fact]
    public void Resolved_without_a_public_reply_stops_first_response_and_reopen_resumes_it()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 14, 9));

        ticket.On(SlaEvent.StatusChanged(TicketStatus.New, TicketStatus.Resolved), Uk(6, 14, 9, 30));
        Assert.Null(ticket.FirstResponse!.MetAt);
        Assert.Null(ticket.FirstResponse.RunningSince);
        Assert.Null(SlaClockRules.MarkBreachedIfDue(ticket.FirstResponse, Uk(6, 15, 9)).BreachedAt);

        ticket.On(SlaEvent.Reopened, Uk(6, 15, 9));
        Assert.Equal(Uk(6, 15, 9, 30), ticket.FirstResponse!.DueAt);
    }

    [Fact]
    public void Closing_with_first_response_unmet_leaves_it_unmet_and_unbreached()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 14, 9));

        ticket.On(SlaEvent.Closed(TicketStatus.New), Uk(6, 14, 9, 30));

        var swept = SlaClockRules.MarkBreachedIfDue(ticket.FirstResponse!, Uk(6, 21, 9));
        Assert.Null(swept.MetAt);
        Assert.Null(swept.BreachedAt);
    }

    [Fact]
    public void Closing_with_first_response_already_overdue_records_the_breach_at_its_due_time()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 14, 9));

        ticket.On(SlaEvent.Closed(TicketStatus.New), Uk(6, 14, 11));

        Assert.Null(ticket.FirstResponse!.MetAt);
        Assert.Equal(Uk(6, 14, 10), ticket.FirstResponse.BreachedAt);
    }

    [Fact]
    public void Closing_a_resolved_ticket_keeps_both_clocks_met()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 14, 9));
        ticket.On(SlaEvent.PublicAgentReply, Uk(6, 14, 9, 30));
        ticket.On(SlaEvent.StatusChanged(TicketStatus.Open, TicketStatus.Resolved), Uk(6, 14, 12));

        ticket.On(SlaEvent.Closed(TicketStatus.Resolved), Uk(6, 17, 12));

        Assert.Equal(Uk(6, 14, 9, 30), ticket.FirstResponse!.MetAt);
        Assert.Equal(Uk(6, 14, 12), ticket.Resolution!.MetAt);
    }

    [Fact]
    public void Priority_raised_mid_ticket_moves_both_due_times_and_can_breach_at_once()
    {
        var ticket = new Ticket().On(SlaEvent.TicketCreated, Uk(6, 14, 9));
        ticket.On(SlaEvent.PublicAgentReply, Uk(6, 14, 9, 30));

        ticket.FirstResponseTarget = new ClockTarget(15, true, 75);
        ticket.ResolutionTarget = new ClockTarget(120, true, 75);
        ticket.On(SlaEvent.PriorityChanged, Uk(6, 14, 13));

        Assert.Equal(Uk(6, 14, 9, 30), ticket.FirstResponse!.MetAt); // met clocks don't change
        Assert.Null(ticket.FirstResponse.BreachedAt);
        Assert.Equal(120, ticket.Resolution!.TargetMinutes);
        Assert.Equal(Uk(6, 14, 13), ticket.Resolution.BreachedAt);
    }

    [Fact]
    public void Around_the_clock_policy_counts_the_weekend()
    {
        var ticket = new Ticket
        {
            FirstResponseTarget = new ClockTarget(15, UsesBusinessHours: false, AtRiskPercent: 75),
            ResolutionTarget = new ClockTarget(240, UsesBusinessHours: false, AtRiskPercent: 75),
        };

        ticket.On(SlaEvent.TicketCreated, Uk(6, 19, 2));

        Assert.Equal(Uk(6, 19, 2, 15), ticket.FirstResponse!.DueAt);
        Assert.Equal(Uk(6, 19, 6), ticket.Resolution!.DueAt);
        Assert.Equal(Uk(6, 19, 5), ticket.Resolution.AtRiskAt);
    }
}
