using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Sla;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Data;

/// <summary>
/// Fills an empty database with realistic tickets and conversations for local development and demos,
/// so the app never opens on a blank queue. Turned on with <c>Seed:SampleTickets</c>.
/// It does nothing once any ticket exists, so it never duplicates itself or touches real data.
/// </summary>
/// <remarks>
/// Every ticket is played through the same domain rules the API uses (priority matrix, status workflow,
/// a staff reply reopening a Pending ticket, SLA clocks moved by <see cref="SlaService"/> at each step), so sample data
/// can't end up in a state the app couldn't produce. Its SLA clocks are real too: depending on when it's seeded, some are
/// at risk or overdue, and the SLA sweep escalates those as it would in production.
/// </remarks>
public static class SampleDataSeeder
{
    private const string Priya = "staff@ticketline.test";
    private const string Tom = "agent@ticketline.test";
    private const string Alex = "admin@ticketline.test";
    private const string Daniel = "daniel.okafor@ticketline.test";
    private const string Sarah = "sarah.collins@ticketline.test";
    private const string Mei = "mei.lin@ticketline.test";
    private const string James = "james.patel@ticketline.test";
    private const string Grace = "grace.wilson@ticketline.test";
    private const string Ruth = "ruth.evans@ticketline.test";

    private static readonly HashSet<string> SupportStaff = [Tom, Alex];

    // Category IDs seeded by the Tickets migration.
    private const int Hardware = 1, Software = 2, Network = 3, Accounts = 4, Email = 5, Printing = 6;

    private abstract record Step(TimeSpan After);

    private sealed record Assign(TimeSpan After, string Agent) : Step(After);

    private sealed record Move(TimeSpan After, string By, TicketStatus Status, string? Resolution = null) : Step(After);

    private sealed record Say(TimeSpan After, string Author, string Body, bool Internal = false) : Step(After);

    private sealed record Sample(
        string Title,
        string Description,
        int CategoryId,
        string Requester,
        Urgency Urgency,
        Impact Impact,
        TimeSpan Age,
        string? Device = null,
        string? Location = null,
        params Step[] Steps);

    private static TimeSpan Minutes(double value) => TimeSpan.FromMinutes(value);
    private static TimeSpan Hours(double value) => TimeSpan.FromHours(value);
    private static TimeSpan Days(double value) => TimeSpan.FromDays(value);

    /// <summary>Oldest first, so ticket numbers rise with the date they were raised.</summary>
    private static readonly Sample[] Samples =
    [
        new("New starter needs a laptop and account",
            "We have a new HR adviser starting a week on Monday. Could you set up a laptop and a network account for them?",
            Accounts, Sarah, Urgency.Medium, Impact.Low, Days(9.5),
            Steps:
            [
                new Assign(Hours(1), Tom),
                new Say(Days(1), Tom, "The laptop and account are ready. Your new starter can collect them from the service desk on their first morning."),
                new Move(Days(1) + Minutes(1), Tom, TicketStatus.Resolved, "Laptop LAPTOP-0412 and a network account set up for the new starter."),
                // What the hourly auto-close job does once a ticket has sat in Resolved for 7 days.
                new Move(Days(8) + Minutes(1), Tom, TicketStatus.Closed),
            ]),

        new("Locked out after changing my password",
            "I changed my password this morning and now it says my account is locked.",
            Accounts, Ruth, Urgency.High, Impact.Low, Days(6),
            Location: "Main reception",
            Steps:
            [
                new Assign(Minutes(5), Alex),
                new Say(Minutes(12), Alex, "I've unlocked your account. Try signing in again with your new password."),
                new Move(Minutes(13), Alex, TicketStatus.Resolved, "Unlocked the account after too many sign-in attempts with the old password."),
                new Say(Minutes(40), Ruth, "All working now, thank you!"),
                new Move(Minutes(41), Ruth, TicketStatus.Closed),
            ]),

        new("Outlook keeps asking for my password",
            "Every few minutes Outlook pops up asking for my password again.",
            Email, James, Urgency.Medium, Impact.Low, Days(5),
            Steps:
            [
                new Say(Minutes(44), James, "It's stopped doing it since I restarted, so I'll withdraw this."),
                new Move(Minutes(45), James, TicketStatus.Closed, "Withdrawn by the requester."),
            ]),

        new("Can't connect to the office Wi-Fi on my phone",
            "My work phone won't join the staff Wi-Fi. It says the password is wrong but I'm typing it correctly.",
            Network, Daniel, Urgency.Low, Impact.Low, Days(4),
            Device: "PHONE-0093",
            Steps:
            [
                new Assign(Minutes(30), Tom),
                new Say(Hours(2), Tom, "I've re-registered your phone for the staff Wi-Fi. Forget the network, join it again and it should connect."),
                new Move(Hours(2) + Minutes(1), Tom, TicketStatus.Resolved, "Re-registered the phone for staff Wi-Fi."),
            ]),

        new("Second monitor for hot desk 14",
            "Hot desk 14 only has one monitor. Could we get a second one like the other desks?",
            Hardware, Ruth, Urgency.Low, Impact.Low, Days(3),
            Location: "Hot desk 14"),

        new("Access to the Finance reports folder",
            "I need read access to the Finance reports folder on the shared drive for month-end.",
            Accounts, Grace, Urgency.Medium, Impact.Low, Days(2),
            Steps:
            [
                new Assign(Hours(1), Tom),
                new Say(Hours(1) + Minutes(5), Tom, "Access to that folder needs your line manager's approval. Could you ask them to reply here or email the service desk?"),
                new Move(Hours(1) + Minutes(6), Tom, TicketStatus.Pending),
            ]),

        new("Floor 2 printer jams on double-sided",
            "Double-sided printing jams every time on the floor 2 printer. Single-sided is fine.",
            Printing, James, Urgency.Low, Impact.Medium, Days(1),
            Device: "PRN-F2-01",
            Location: "Floor 2, by the kitchen"),

        new("No sound in Teams meetings",
            "Since this morning I can't hear anyone in Teams meetings. Other sounds on the laptop work.",
            Software, Grace, Urgency.High, Impact.Low, Hours(5),
            Device: "LAPTOP-0388",
            Steps:
            [
                new Assign(Minutes(15), Tom),
                new Say(Minutes(20), Tom, "Looks like the audio driver update from last night. Rolling it back usually fixes this model.", Internal: true),
                new Say(Minutes(22), Tom, "I'm going to connect remotely to roll back an audio update. Is now a good time?"),
                new Say(Minutes(30), Grace, "Yes, go ahead."),
            ]),

        new("Shared mailbox missing from Outlook",
            "The pharmacy orders shared mailbox has disappeared from Outlook this morning, for everyone on the team.",
            Email, Mei, Urgency.Medium, Impact.Medium, Hours(3),
            Steps:
            [
                new Assign(Minutes(20), Alex),
                new Say(Minutes(25), Alex, "Mailbox permissions were reset by last night's sync. Re-adding the Pharmacy group.", Internal: true),
            ]),

        new("Laptop won't charge",
            "The charging light doesn't come on with my charger or a colleague's. Battery is at 15%.",
            Hardware, Sarah, Urgency.High, Impact.Low, Hours(2),
            Device: "LAPTOP-0142",
            Location: "Floor 2",
            Steps:
            [
                new Assign(Minutes(10), Tom),
                new Say(Minutes(15), Tom, "Could you try a different wall socket and tell me if the charging light comes on? If not, I'll bring a spare up."),
                new Move(Minutes(16), Tom, TicketStatus.Pending),
            ]),

        new("Pharmacy label printer printing blank labels",
            "The label printer in the dispensary is feeding labels through but they come out blank.",
            Printing, Mei, Urgency.High, Impact.Medium, Minutes(50),
            Device: "PRN-PH-02",
            Location: "Pharmacy dispensary",
            Steps:
            [
                new Assign(Minutes(5), Alex),
                new Say(Minutes(8), Alex, "Heading down now with a spare ribbon."),
            ]),

        new("VPN drops every few minutes",
            "Working from home today and the VPN disconnects roughly every five minutes, which cuts off my Teams calls.",
            Network, Daniel, Urgency.High, Impact.Medium, Minutes(25),
            Device: "LAPTOP-0217"),

        new("Payroll system won't load for anyone in Finance",
            "Since about 9:10 the payroll app shows a blank screen after signing in. It's the same for the whole Finance team. Payroll has to be submitted by 3pm today.",
            Software, Priya, Urgency.High, Impact.High, Minutes(12),
            Location: "Floor 3, east wing",
            Steps:
            [
                new Assign(Minutes(1), Tom),
                new Say(Minutes(2), Priya, "Tried Chrome and Edge, same blank screen. Colleagues on floor 2 have it too."),
                new Say(Minutes(9), Tom, "Supplier's status page shows an outage. Raised it with them.", Internal: true),
                new Say(Minutes(11), Tom, "Thanks Priya. The supplier is working on a fix. I'll update you by 10:30."),
            ]),
    ];

    /// <summary>How many tickets a seed creates.</summary>
    public static int TicketCount => Samples.Length;

    /// <summary>Seeds the sample tickets if the database has none. Returns how many tickets it created.</summary>
    public static async Task<int> SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var db = services.GetRequiredService<TicketlineDbContext>();
        var sla = services.GetRequiredService<SlaService>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();

        if (await db.Tickets.AnyAsync(cancellationToken))
        {
            return 0;
        }

        var emails = Samples
            .SelectMany(s => s.Steps.Select(PersonIn).Append(s.Requester))
            .Distinct()
            .ToList();
        var people = await db.Users
            .Where(u => u.Email != null && emails.Contains(u.Email))
            .ToDictionaryAsync(u => u.Email!, cancellationToken);
        var missing = emails.Where(email => !people.ContainsKey(email)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Sample tickets need the demo users (turn on Seed:DemoUsers). Missing: {string.Join(", ", missing)}");
        }

        // New tickets go to their category's team, as they will when raised through the API.
        var teamByCategory = await db.Categories
            .ToDictionaryAsync(c => c.Id, c => c.DefaultTeamId, cancellationToken);

        // All or nothing: a failure halfway must not leave a few tickets behind, because any ticket
        // at all makes the next start skip seeding for good.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        foreach (var sample in Samples)
        {
            var created = now - sample.Age;
            var ticket = Raise(sample, created, people);
            ticket.SetTeam(teamByCategory.GetValueOrDefault(sample.CategoryId));
            db.Tickets.Add(ticket);
            await sla.OnCreatedAsync(ticket, cancellationToken);

            var comments = await PlayAsync(sample, ticket, created, now, people, sla, cancellationToken);
            await db.SaveChangesAsync(cancellationToken); // gives the ticket its number, which comments need

            foreach (var (at, author, body, isInternal) in comments)
            {
                db.TicketComments.Add(TicketComment.Create(ticket.Id, author.Id, body, isInternal, at));
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Samples.Length;
    }

    private static Ticket Raise(Sample sample, DateTimeOffset created, IReadOnlyDictionary<string, AppUser> people)
    {
        var requester = people[sample.Requester];
        var ticket = new Ticket
        {
            Title = sample.Title,
            Description = sample.Description,
            CategoryId = sample.CategoryId,
            AffectedDevice = sample.Device,
            Location = sample.Location,
            Department = requester.Department,
            RequesterId = requester.Id,
            CreatedAt = created,
            UpdatedAt = created,
        };
        ticket.SetPriorityInputs(sample.Impact, sample.Urgency);
        return ticket;
    }

    private static async Task<List<(DateTimeOffset At, AppUser Author, string Body, bool IsInternal)>> PlayAsync(
        Sample sample,
        Ticket ticket,
        DateTimeOffset created,
        DateTimeOffset now,
        IReadOnlyDictionary<string, AppUser> people,
        SlaService sla,
        CancellationToken cancellationToken)
    {
        var comments = new List<(DateTimeOffset, AppUser, string, bool)>();

        foreach (var step in sample.Steps.OrderBy(s => s.After))
        {
            var at = created + step.After;
            if (at > now)
            {
                throw new InvalidOperationException($"Sample \"{sample.Title}\" has a step in the future.");
            }

            switch (step)
            {
                case Assign assign:
                    var before = ticket.Status;
                    ticket.AssignTo(people[assign.Agent].Id, at);
                    await sla.OnStatusChangedAsync(ticket, before, ticket.Status, at, cancellationToken);
                    break;

                case Move move:
                    var check = TicketWorkflow.Check(ticket.Status, move.Status, SupportStaff.Contains(move.By), move.Resolution);
                    if (check != StatusChangeError.None)
                    {
                        throw new InvalidOperationException(
                            $"Sample \"{sample.Title}\": {ticket.Status} → {move.Status} by {move.By} breaks the workflow ({check}).");
                    }
                    await sla.MoveAsync(ticket, move.Status, move.Resolution, at, cancellationToken);
                    break;

                case Say say:
                    if (ticket.Status == TicketStatus.Closed)
                    {
                        throw new InvalidOperationException($"Sample \"{sample.Title}\" comments on a closed ticket.");
                    }
                    var fromStaff = !SupportStaff.Contains(say.Author);
                    if (say.Internal && fromStaff)
                    {
                        throw new InvalidOperationException($"Sample \"{sample.Title}\" has an internal note from staff.");
                    }
                    comments.Add((at, people[say.Author], say.Body, say.Internal));
                    // Same rules as the comments API: a public reply from IT meets the first response, and a
                    // staff reply is what a Pending ticket was waiting for.
                    if (!fromStaff && !say.Internal)
                    {
                        await sla.OnPublicAgentReplyAsync(ticket, at, cancellationToken);
                    }
                    if (fromStaff && ticket.Status == TicketStatus.Pending)
                    {
                        await sla.MoveAsync(ticket, TicketStatus.Open, resolution: null, at, cancellationToken);
                    }
                    break;
            }
        }

        return comments;
    }

    private static string PersonIn(Step step) => step switch
    {
        Assign assign => assign.Agent,
        Move move => move.By,
        Say say => say.Author,
        _ => throw new ArgumentOutOfRangeException(nameof(step)),
    };
}
