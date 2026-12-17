using SmtpServer.Protocol;
using Ticketline.Api.Mail;
using Ticketline.Api.Mail.Inbound;

namespace Ticketline.Api.Tests.Mail;

[Collection(DatabaseCollection.Name)]
public sealed class OutboxDispatcherTests(PostgresApiFactory factory) : IAsyncLifetime
{
    private TestSmtpServer _smtp = null!;
    private MailTestKit _kit = null!;
    private int _ticket;
    private int _otherTicket;

    public async Task InitializeAsync()
    {
        _smtp = await TestSmtpServer.StartAsync();
        _kit = new MailTestKit(factory, _smtp.Port);
        await _kit.ClearOutboxAsync();

        using var staff = await factory.SignInAsync(TestUsers.Staff);
        _ticket = (await staff.RaiseAsync($"Outbox {TicketTestHelpers.Token()}")).Id;
        _otherTicket = (await staff.RaiseAsync($"Outbox {TicketTestHelpers.Token()}")).Id;
    }

    public async Task DisposeAsync()
    {
        await _kit.ClearOutboxAsync();
        await _smtp.DisposeAsync();
    }

    [Fact]
    public async Task Sends_a_plain_text_email_with_threading_and_no_auto_reply_headers()
    {
        var row = await _kit.EnqueueAsync(Email(_ticket, "Tom replied on your ticket.") with
        {
            CanMerge = false,
            InReplyTo = "tl.1.1.abcdef012345@ticketline.test",
            ReplyTo = "support+tl1.abcdefghij@ticketline.test",
        });

        var result = await _kit.RunAsync();

        Assert.Equal(1, result.Sent);
        var message = Assert.Single(_smtp.Received);
        Assert.Equal("support@ticketline.test", message.From.Mailboxes.Single().Address);
        Assert.Equal(TestUsers.Staff, message.To.Mailboxes.Single().Address);
        Assert.Equal("support+tl1.abcdefghij@ticketline.test", message.ReplyTo.Mailboxes.Single().Address);
        Assert.Equal("Update on your ticket", message.Subject);
        Assert.Equal(row.MessageId, message.MessageId);
        Assert.Equal("tl.1.1.abcdef012345@ticketline.test", message.InReplyTo);
        Assert.Equal(["tl.1.1.abcdef012345@ticketline.test"], message.References);
        Assert.Equal("auto-generated", message.Headers["Auto-Submitted"]);
        Assert.Equal("All", message.Headers["X-Auto-Response-Suppress"]);
        Assert.Equal(ReplyTextExtractor.ReplyMarker + "\n\nTom replied on your ticket.", message.TextBody?.Trim().ReplaceLineEndings("\n"));
        Assert.Null(message.HtmlBody);

        var sent = await _kit.ReloadAsync(row.Id);
        Assert.Equal(OutboundEmailStatus.Sent, sent.Status);
        Assert.Equal(MailTestKit.T0, sent.SentAt);
        Assert.Equal(1, sent.Attempts);
        Assert.Null(sent.LockedUntil);
        Assert.Null(sent.LeaseId);
        Assert.Null(sent.LastError);
    }

    [Fact]
    public async Task Emails_to_the_same_person_about_the_same_ticket_within_the_window_go_out_as_one()
    {
        var first = await _kit.EnqueueAsync(Email(_ticket, "Tom replied."));
        _kit.At(TimeSpan.FromSeconds(30));
        var toSomeoneElse = await _kit.EnqueueAsync(Email(_ticket, "Assigned to you.") with { RecipientAddress = TestUsers.Agent });
        _kit.At(TimeSpan.FromSeconds(40));
        var otherTicket = await _kit.EnqueueAsync(Email(_otherTicket, "Your other ticket."));
        _kit.At(TimeSpan.FromSeconds(60));
        var second = await _kit.EnqueueAsync(Email(_ticket, "Tom is waiting for your reply."));
        _kit.At(TimeSpan.FromSeconds(121));
        var tooLate = await _kit.EnqueueAsync(Email(_ticket, "Resolved."));

        // Nothing is due until the first email's window closes.
        _kit.At(TimeSpan.FromSeconds(100));
        Assert.Equal(0, (await _kit.RunAsync()).Claimed);
        Assert.Empty(_smtp.Received);

        _kit.At(TimeSpan.FromSeconds(125));
        var result = await _kit.RunAsync();
        Assert.Equal((1, 1), (result.Sent, result.Merged));

        var merged = Assert.Single(_smtp.Received);
        Assert.Equal(first.MessageId, merged.MessageId);
        Assert.Equal(TestUsers.Staff, merged.To.Mailboxes.Single().Address);
        Assert.Equal(
            ReplyTextExtractor.ReplyMarker + "\n\nTom replied." + OutboundMessageBuilder.SectionSeparator + "Tom is waiting for your reply.",
            merged.TextBody?.Trim().ReplaceLineEndings("\n"));
        Assert.Equal(OutboundEmailStatus.Sent, (await _kit.ReloadAsync(first.Id)).Status);
        var secondRow = await _kit.ReloadAsync(second.Id);
        Assert.Equal(OutboundEmailStatus.Merged, secondRow.Status);
        Assert.Equal(first.Id, secondRow.MergedIntoId);

        // The others wait for their own windows and go out on their own.
        foreach (var pending in new[] { toSomeoneElse, otherTicket, tooLate })
        {
            Assert.Equal(OutboundEmailStatus.Pending, (await _kit.ReloadAsync(pending.Id)).Status);
            Assert.Equal(0, (await _kit.ReloadAsync(pending.Id)).Attempts);
        }

        _kit.At(TimeSpan.FromSeconds(245));
        Assert.Equal(3, (await _kit.RunAsync()).Sent);
        Assert.Equal(4, _smtp.Received.Count);
        Assert.Equal(
            [toSomeoneElse.MessageId, otherTicket.MessageId, tooLate.MessageId],
            _smtp.Received.Skip(1).Select(m => m.MessageId));
    }

    [Fact]
    public async Task A_temporary_refusal_is_retried_after_a_doubling_wait_until_the_tries_run_out()
    {
        _kit.Options.Outbox.MaxAttempts = 3;
        _smtp.RefuseWith = SmtpReplyCode.Aborted; // 451: try again later
        var row = await _kit.EnqueueAsync(Email(ticketId: null, "Hello"));

        var first = await _kit.RunAsync();
        Assert.Equal(1, first.Retrying);
        var afterFirst = await _kit.ReloadAsync(row.Id);
        Assert.Equal(OutboundEmailStatus.Pending, afterFirst.Status);
        Assert.Equal(1, afterFirst.Attempts);
        Assert.Equal(MailTestKit.T0.AddMinutes(1), afterFirst.NextAttemptAt);
        Assert.Contains("451", afterFirst.LastError);

        _kit.At(TimeSpan.FromSeconds(59));
        Assert.Equal(0, (await _kit.RunAsync()).Claimed); // not due yet

        _kit.At(TimeSpan.FromMinutes(1));
        await _kit.RunAsync();
        var afterSecond = await _kit.ReloadAsync(row.Id);
        Assert.Equal(2, afterSecond.Attempts);
        Assert.Equal(MailTestKit.T0.AddMinutes(1 + 2), afterSecond.NextAttemptAt);

        _kit.At(TimeSpan.FromMinutes(3));
        var last = await _kit.RunAsync();
        Assert.Equal(1, last.Failed);
        var failed = await _kit.ReloadAsync(row.Id);
        Assert.Equal(OutboundEmailStatus.Failed, failed.Status);
        Assert.Equal(3, failed.Attempts);
        Assert.Empty(_smtp.Received);

        _kit.At(TimeSpan.FromHours(1));
        Assert.Equal(0, (await _kit.RunAsync()).Claimed); // failed rows are left alone
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(5, 16)]
    [InlineData(9, 256)]
    [InlineData(10, 360)] // 512 minutes would be past the 6-hour cap
    [InlineData(20, 360)]
    public void The_wait_between_tries_doubles_from_a_minute_up_to_six_hours(int attempts, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), OutboxDispatcher.BackoffAfter(attempts));

    [Fact]
    public async Task A_permanent_refusal_fails_straight_away_without_keeping_the_address()
    {
        _smtp.RefuseWith = SmtpReplyCode.MailboxUnavailable; // 550
        var row = await _kit.EnqueueAsync(Email(ticketId: null, "Hello"));

        var result = await _kit.RunAsync();

        Assert.Equal(1, result.Failed);
        var failed = await _kit.ReloadAsync(row.Id);
        Assert.Equal(OutboundEmailStatus.Failed, failed.Status);
        Assert.Equal(1, failed.Attempts);
        Assert.Contains("550", failed.LastError);
        Assert.Contains("[address]", failed.LastError);
        Assert.DoesNotContain("@", failed.LastError);
    }

    [Fact]
    public async Task When_the_mail_server_cant_be_reached_the_whole_batch_waits_for_another_try()
    {
        _kit.Options.Smtp.Port = TestSmtpServer.FreePort();
        var rows = new List<OutboundEmail>();
        for (var i = 0; i < 3; i++)
        {
            rows.Add(await _kit.EnqueueAsync(Email(ticketId: null, $"Hello {i}")));
        }

        var result = await _kit.RunAsync();

        Assert.Equal((3, 3, 0), (result.Claimed, result.Retrying, result.Sent));
        foreach (var row in rows)
        {
            var saved = await _kit.ReloadAsync(row.Id);
            Assert.Equal(OutboundEmailStatus.Pending, saved.Status);
            Assert.Equal(1, saved.Attempts);
            Assert.Equal(MailTestKit.T0.AddMinutes(1), saved.NextAttemptAt);
            Assert.StartsWith("Couldn't connect to the mail server.", saved.LastError);
        }
    }

    [Fact]
    public async Task Two_senders_running_at_once_never_send_the_same_email_twice()
    {
        _smtp.Delay = TimeSpan.FromMilliseconds(15);
        const int count = 45;
        var queued = new List<OutboundEmail>();
        for (var i = 0; i < count; i++)
        {
            queued.Add(await _kit.EnqueueAsync(Email(ticketId: null, $"Hello {i}")));
        }

        var firstRound = await Task.WhenAll(_kit.RunAsync(), _kit.RunAsync());
        // Each claimed its own full batch: the work was split, not shared.
        Assert.Equal([OutboxDispatcher.BatchSize, OutboxDispatcher.BatchSize], firstRound.Select(r => r.Claimed));
        for (var round = 0; round < 10 && _smtp.Received.Count < count; round++)
        {
            await Task.WhenAll(_kit.RunAsync(), _kit.RunAsync());
        }

        Assert.Equal(count, _smtp.Received.Count);
        Assert.Equal(queued.Select(q => q.MessageId).Order(), _smtp.Received.Select(m => m.MessageId).Order());
        foreach (var row in queued)
        {
            var saved = await _kit.ReloadAsync(row.Id);
            Assert.Equal(OutboundEmailStatus.Sent, saved.Status);
            Assert.Equal(1, saved.Attempts); // claimed exactly once
        }
    }

    [Fact]
    public async Task An_email_whose_sender_stopped_mid_send_is_taken_back_and_sent_with_the_same_message_id()
    {
        var stranded = await _kit.EnqueueAsync(Email(ticketId: null, "Hello"));
        var outOfTries = await _kit.EnqueueAsync(Email(ticketId: null, "Hello again"));
        await Strand(stranded.Id, attempts: 1);
        await Strand(outOfTries.Id, attempts: _kit.Options.Outbox.MaxAttempts);

        // While the dead sender's claim still holds, nobody touches either email.
        _kit.At(TimeSpan.FromMinutes(1));
        Assert.Equal((0, 0), ((await _kit.RunAsync()).Recovered, _smtp.Received.Count));

        _kit.At(TimeSpan.FromMinutes(3));
        var result = await _kit.RunAsync();

        Assert.Equal(2, result.Recovered);
        var resent = Assert.Single(_smtp.Received);
        Assert.Equal(stranded.MessageId, resent.MessageId);
        var sent = await _kit.ReloadAsync(stranded.Id);
        Assert.Equal(OutboundEmailStatus.Sent, sent.Status);
        Assert.Equal(2, sent.Attempts);

        var failed = await _kit.ReloadAsync(outOfTries.Id);
        Assert.Equal(OutboundEmailStatus.Failed, failed.Status);
        Assert.Null(failed.LeaseId);
        Assert.StartsWith("Sending was interrupted", failed.LastError);
    }

    [Fact]
    public async Task Does_nothing_when_nothing_is_due()
    {
        Assert.Equal(new OutboxRunResult(0, 0, 0, 0, 0, 0), await _kit.RunAsync());
        Assert.Empty(_smtp.Received);
    }

    /// <summary>Makes the row look claimed at T0 by a sender that then stopped, so its claim runs out at T0 + 2 minutes.</summary>
    private Task Strand(long id, int attempts) => _kit.ChangeAsync(id, row =>
    {
        row.Status = OutboundEmailStatus.Sending;
        row.Attempts = attempts;
        row.LeaseId = Guid.NewGuid();
        row.LockedUntil = MailTestKit.T0 + OutboxDispatcher.LeaseDuration;
    });

    private static OutgoingEmail Email(int? ticketId, string body) => new(
        RecipientAddress: TestUsers.Staff,
        Kind: "test",
        Subject: "Update on your ticket",
        TextBody: body,
        TicketId: ticketId);
}
