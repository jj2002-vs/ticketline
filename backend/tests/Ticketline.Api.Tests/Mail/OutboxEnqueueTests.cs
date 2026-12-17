using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Data;
using Ticketline.Api.Mail;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests.Mail;

[Collection(DatabaseCollection.Name)]
public sealed class OutboxEnqueueTests(PostgresApiFactory factory) : IAsyncLifetime
{
    private MailTestKit _kit = null!;
    private int _ticket;
    private Guid _staff;

    public async Task InitializeAsync()
    {
        _kit = new MailTestKit(factory, smtpPort: 25);
        await _kit.ClearOutboxAsync();
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        _ticket = (await staff.RaiseAsync($"Outbox {TicketTestHelpers.Token()}")).Id;
        _staff = await factory.UserIdAsync(TestUsers.Staff);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_queued_email_is_saved_with_the_change_it_belongs_to()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();

        db.TicketComments.Add(TicketComment.Create(_ticket, _staff, "Any news?", isInternal: false, _kit.Clock.GetUtcNow()));
        var row = await Outbox(db).EnqueueAsync(Email(ticketId: _ticket));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        var saved = await _kit.ReloadAsync(row!.Id);
        Assert.Equal(OutboundEmailStatus.Pending, saved.Status);
        Assert.Equal(MailTestKit.T0, saved.CreatedAt);
        Assert.True(saved.CanMerge);
        Assert.Equal(MailTestKit.T0.AddSeconds(120), saved.NotBefore); // waits for the merge window
        Assert.Equal(saved.NotBefore, saved.NextAttemptAt);
        Assert.Equal(0, saved.Attempts);
        Assert.Matches($@"^tl\.{_ticket}\.{saved.Id}\.[0-9a-f]{{12}}@ticketline\.test$", saved.MessageId);
    }

    [Fact]
    public async Task A_queued_email_is_discarded_when_its_change_is_rolled_back()
    {
        long id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            id = (await Outbox(db).EnqueueAsync(Email(ticketId: _ticket)))!.Id;
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        Assert.False(await AnyAsync(id));
    }

    [Fact]
    public async Task A_queued_email_is_discarded_when_saving_its_change_fails()
    {
        long id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
            // A comment on a ticket that doesn't exist: the save fails on its foreign key.
            db.TicketComments.Add(TicketComment.Create(int.MaxValue, _staff, "Lost", isInternal: false, _kit.Clock.GetUtcNow()));
            id = (await Outbox(db).EnqueueAsync(Email(ticketId: _ticket)))!.Id;
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        Assert.False(await AnyAsync(id));
    }

    [Fact]
    public async Task Emails_not_about_a_ticket_or_marked_unmergeable_go_out_straight_away()
    {
        var general = await _kit.EnqueueAsync(Email(ticketId: null));
        var escalation = await _kit.EnqueueAsync(Email(ticketId: _ticket) with { CanMerge = false });

        foreach (var row in new[] { general, escalation })
        {
            var saved = await _kit.ReloadAsync(row.Id);
            Assert.False(saved.CanMerge);
            Assert.Equal(MailTestKit.T0, saved.NextAttemptAt);
        }

        Assert.StartsWith("tl.0.", (await _kit.ReloadAsync(general.Id)).MessageId);
    }

    [Fact]
    public async Task Nothing_is_queued_while_mail_is_switched_off()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();
        var off = new MailOptions { Enabled = false };

        var row = await new NotificationOutbox(db, MailTestKit.Wrap(off), _kit.Clock).EnqueueAsync(Email(ticketId: _ticket));

        Assert.Null(row);
        Assert.Empty(db.ChangeTracker.Entries<OutboundEmail>());
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("Priya <priya@ticketline.test>")]
    [InlineData("priya@ticketline.test\r\nBcc: everyone@ticketline.test")]
    [InlineData("priya@ticketline.test, alex@ticketline.test")]
    public async Task Only_a_single_plain_address_is_accepted(string address)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketlineDbContext>();

        await Assert.ThrowsAsync<ArgumentException>(() => Outbox(db).EnqueueAsync(Email(ticketId: null) with { RecipientAddress = address }));
    }

    [Fact]
    public async Task Line_breaks_and_control_characters_are_taken_out_of_the_subject()
    {
        var row = await _kit.EnqueueAsync(Email(ticketId: null) with { Subject = "Printer\r\nBcc: everyone@ticketline.test\u0007 jammed" });

        Assert.Equal("Printer Bcc: everyone@ticketline.test jammed", (await _kit.ReloadAsync(row.Id)).Subject);
    }

    private NotificationOutbox Outbox(TicketlineDbContext db) => new(db, MailTestKit.Wrap(_kit.Options), _kit.Clock);

    private static OutgoingEmail Email(int? ticketId) => new(
        RecipientAddress: TestUsers.Staff,
        Kind: "test",
        Subject: "Your ticket",
        TextBody: "Something happened on your ticket.",
        TicketId: ticketId);

    private async Task<bool> AnyAsync(long id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TicketlineDbContext>().OutboundEmails.AnyAsync(e => e.Id == id);
    }
}
