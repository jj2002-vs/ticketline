using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Mail;
using Ticketline.Api.Sla;
using Ticketline.Api.Teams;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;
using RoleNames = Ticketline.Api.Auth.Roles; // 'Roles' alone is the DbSet inherited from IdentityDbContext

namespace Ticketline.Api.Data;

public sealed class TicketlineDbContext(DbContextOptions<TicketlineDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
    public DbSet<BusinessCalendar> BusinessCalendars => Set<BusinessCalendar>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<SlaClock> SlaClocks => Set<SlaClock>();
    public DbSet<Escalation> Escalations => Set<Escalation>();
    public DbSet<OutboundEmail> OutboundEmails => Set<OutboundEmail>();

    /// <summary>Keys that encrypt sign-in cookies, shared by every API instance and kept across restarts.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Trigram matching for ticket search (see the title index below). A trusted extension, so the database
        // owner can create it without superuser rights.
        builder.HasPostgresExtension("pg_trgm");

        ConfigureTickets(builder);
        ConfigureTeamsAndSla(builder);
        ConfigureMail(builder);

        // Plain table names instead of Identity's AspNet* defaults.
        // Columns become snake_case through UseSnakeCaseNamingConvention().
        builder.Entity<AppUser>(user =>
        {
            user.ToTable("users");
            user.Property(u => u.DisplayName).HasMaxLength(100);
            user.Property(u => u.Department).HasMaxLength(100);
        });
        builder.Entity<IdentityRole<Guid>>().ToTable("roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        builder.Entity<DataProtectionKey>().ToTable("data_protection_keys");

        // Roles are part of the schema, so every environment has them. Fixed IDs and stamps
        // keep this data identical between migrations.
        builder.Entity<IdentityRole<Guid>>().HasData(
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0001", RoleNames.Staff),
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0002", RoleNames.Agent),
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0003", RoleNames.Admin));
    }

    private static void ConfigureTickets(ModelBuilder builder)
    {
        builder.Entity<Category>(category =>
        {
            category.ToTable("categories");
            category.Property(c => c.Id).ValueGeneratedNever();
            category.Property(c => c.Name).HasMaxLength(50);
            category.HasIndex(c => c.Name).IsUnique();
            category.HasOne<Team>().WithMany().HasForeignKey(c => c.DefaultTeamId).OnDelete(DeleteBehavior.SetNull);
            category.HasData(
                new Category { Id = 1, Name = "Hardware", DefaultTeamId = TeamIds.DesktopSupport },
                new Category { Id = 2, Name = "Software", DefaultTeamId = TeamIds.ServiceDesk },
                new Category { Id = 3, Name = "Network", DefaultTeamId = TeamIds.Infrastructure },
                new Category { Id = 4, Name = "Accounts & access", DefaultTeamId = TeamIds.ServiceDesk },
                new Category { Id = 5, Name = "Email", DefaultTeamId = TeamIds.ServiceDesk },
                new Category { Id = 6, Name = "Printing", DefaultTeamId = TeamIds.DesktopSupport },
                new Category { Id = 7, Name = "Other", DefaultTeamId = TeamIds.ServiceDesk });
        });

        builder.Entity<Ticket>(ticket =>
        {
            ticket.ToTable("tickets");

            // Ticket numbers start at 1001 so references look like TL-1001, not TL-1.
            ticket.Property(t => t.Id).UseIdentityAlwaysColumn().HasIdentityOptions(startValue: 1001);

            ticket.Property(t => t.Title).HasMaxLength(200);
            ticket.Property(t => t.Description).HasMaxLength(5000);
            ticket.Property(t => t.AffectedDevice).HasMaxLength(100);
            ticket.Property(t => t.Department).HasMaxLength(100);
            ticket.Property(t => t.Location).HasMaxLength(100);
            ticket.Property(t => t.Resolution).HasMaxLength(2000);

            // Readable values in the database; priority stays numeric so it sorts P1 → P5.
            ticket.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            ticket.Property(t => t.Impact).HasConversion<string>().HasMaxLength(10);
            ticket.Property(t => t.Urgency).HasConversion<string>().HasMaxLength(10);

            ticket.Property(t => t.Version).IsRowVersion();

            ticket.HasOne(t => t.Category).WithMany().HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
            ticket.HasOne(t => t.Requester).WithMany().HasForeignKey(t => t.RequesterId).OnDelete(DeleteBehavior.Restrict);
            ticket.HasOne(t => t.Assignee).WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.SetNull);
            ticket.HasOne(t => t.Team).WithMany().HasForeignKey(t => t.TeamId).OnDelete(DeleteBehavior.SetNull);

            ticket.HasIndex(t => t.Status);
            ticket.HasIndex(t => t.TeamId);
            ticket.HasIndex(t => t.RequesterId);
            ticket.HasIndex(t => t.AssigneeId);

            // Lists default to newest first (and offer oldest first). Without this, a page of the closed history
            // means reading and sorting every closed ticket.
            ticket.HasIndex(t => new { t.CreatedAt, t.Id });

            // Search matches anywhere in the title (ILIKE '%term%'), which a plain index can't serve. Terms of three
            // or more characters use this trigram index; shorter ones still work, by reading the table.
            ticket.HasIndex(t => t.Title)
                .HasDatabaseName("ix_tickets_title_trgm")
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
        });

        builder.Entity<TicketComment>(comment =>
        {
            comment.ToTable("ticket_comments");
            comment.Property(c => c.Id).UseIdentityAlwaysColumn();
            comment.Property(c => c.Body).HasMaxLength(5000);
            comment.Ignore(c => c.IsDeleted);

            comment.HasOne(c => c.Ticket).WithMany().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
            comment.HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);

            // Threads are always read for one ticket, oldest first.
            comment.HasIndex(c => new { c.TicketId, c.CreatedAt });
        });
    }

    private static void ConfigureTeamsAndSla(ModelBuilder builder)
    {
        builder.Entity<BusinessCalendar>(calendar =>
        {
            calendar.ToTable("business_calendars");
            // Seeded rows use fixed small IDs; ones admins add later start at 100 so they never collide.
            calendar.Property(c => c.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 100);
            calendar.Property(c => c.Name).HasMaxLength(80);
            calendar.Property(c => c.TimeZoneId).HasMaxLength(64);
            calendar.Property(c => c.HolidayDivision).HasMaxLength(40);
            calendar.HasIndex(c => c.Name).IsUnique();
            calendar.HasData(new BusinessCalendar
            {
                Id = CalendarIds.UkEnglandAndWales,
                Name = "UK – England & Wales",
                TimeZoneId = "Europe/London",
                HolidayDivision = "england-and-wales",
                WorkDays = WorkWeek.Weekdays,
                OpensAt = new TimeOnly(9, 0),
                ClosesAt = new TimeOnly(17, 0),
            });
        });

        builder.Entity<Holiday>(holiday =>
        {
            holiday.ToTable("holidays");
            holiday.Property(h => h.Division).HasMaxLength(40);
            holiday.Property(h => h.Title).HasMaxLength(120);
            holiday.Property(h => h.Source).HasConversion<string>().HasMaxLength(10);
            holiday.HasIndex(h => new { h.Division, h.Date }).IsUnique();
        });

        builder.Entity<Team>(team =>
        {
            team.ToTable("teams");
            team.Property(t => t.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 100);
            team.Property(t => t.Name).HasMaxLength(80);
            team.HasIndex(t => t.Name).IsUnique();
            team.HasOne(t => t.Calendar).WithMany().HasForeignKey(t => t.CalendarId).OnDelete(DeleteBehavior.Restrict);
            team.HasOne(t => t.Lead).WithMany().HasForeignKey(t => t.LeadId).OnDelete(DeleteBehavior.SetNull);
            team.HasData(
                new Team { Id = TeamIds.ServiceDesk, Name = "Service Desk", CalendarId = CalendarIds.UkEnglandAndWales },
                new Team { Id = TeamIds.DesktopSupport, Name = "Desktop Support", CalendarId = CalendarIds.UkEnglandAndWales },
                new Team { Id = TeamIds.Infrastructure, Name = "Infrastructure", CalendarId = CalendarIds.UkEnglandAndWales });
        });

        builder.Entity<TeamMember>(member =>
        {
            member.ToTable("team_members");
            member.HasKey(m => new { m.TeamId, m.UserId });
            member.HasOne(m => m.Team).WithMany().HasForeignKey(m => m.TeamId).OnDelete(DeleteBehavior.Cascade);
            member.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
            member.HasIndex(m => m.UserId);
        });

        builder.Entity<SlaPolicy>(policy =>
        {
            policy.ToTable("sla_policies");
            policy.HasKey(p => p.Priority);
            policy.Property(p => p.Priority).HasConversion<string>().HasMaxLength(20).ValueGeneratedNever();
            // Targets in minutes (business minutes unless the policy runs 24/7): P1 15m / 4h … P5 2 days / 10 days.
            policy.HasData(
                Policy(Priority.Critical, firstResponse: 15, resolution: 4 * 60),
                Policy(Priority.High, firstResponse: 60, resolution: 8 * 60),
                Policy(Priority.Medium, firstResponse: 4 * 60, resolution: 24 * 60),
                Policy(Priority.Low, firstResponse: 8 * 60, resolution: 40 * 60),
                Policy(Priority.Planning, firstResponse: 16 * 60, resolution: 80 * 60));
        });

        builder.Entity<SlaClock>(clock =>
        {
            clock.ToTable("sla_clocks");
            clock.HasKey(c => new { c.TicketId, c.Kind });
            clock.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            clock.HasOne(c => c.Ticket).WithMany().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);

            // The sweep only ever looks at clocks that are still open (not met, not yet breached).
            clock.HasIndex(c => c.DueAt)
                .HasDatabaseName("ix_sla_clocks_due_at_open")
                .HasFilter("met_at IS NULL AND breached_at IS NULL");
            clock.HasIndex(c => c.AtRiskAt)
                .HasDatabaseName("ix_sla_clocks_at_risk_at_open")
                .HasFilter("met_at IS NULL AND breached_at IS NULL");
            // Unmet clocks, breached ones included: what "Due soonest" sorts by. Met clocks (nearly all of them, over
            // time) drop out, so the queue's cost tracks open work rather than history.
            clock.HasIndex(c => c.TicketId)
                .HasDatabaseName("ix_sla_clocks_ticket_id_unmet")
                .HasFilter("met_at IS NULL");
        });

        builder.Entity<Escalation>(escalation =>
        {
            escalation.ToTable("escalations");
            escalation.Property(e => e.Id).UseIdentityAlwaysColumn();
            escalation.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            escalation.Property(e => e.ClockKind).HasConversion<string>().HasMaxLength(20);
            escalation.Property(e => e.PriorityBefore).HasConversion<string>().HasMaxLength(20);
            escalation.Property(e => e.PriorityAfter).HasConversion<string>().HasMaxLength(20);
            escalation.HasOne(e => e.Ticket).WithMany().HasForeignKey(e => e.TicketId).OnDelete(DeleteBehavior.Cascade);
            escalation.HasOne(e => e.NotifiedUser).WithMany().HasForeignKey(e => e.NotifiedUserId).OnDelete(DeleteBehavior.SetNull);

            // Each ticket's clock can go at-risk once and breach once, so a re-run sweep can't escalate twice.
            escalation.HasIndex(e => new { e.TicketId, e.ClockKind, e.Kind }).IsUnique();
            // A lead's unread notifications.
            escalation.HasIndex(e => e.NotifiedUserId).HasFilter("acknowledged_at IS NULL");
        });
    }

    private static void ConfigureMail(ModelBuilder builder)
    {
        // Outbox IDs come from a hi-lo sequence, so a row has its ID (and so its Message-ID) as soon as it's queued.
        builder.HasSequence<long>("outbound_emails_hilo").IncrementsBy(10);

        builder.Entity<OutboundEmail>(email =>
        {
            email.ToTable("outbound_emails");
            email.Property(e => e.Id).UseHiLo("outbound_emails_hilo");
            email.Property(e => e.RecipientAddress).HasMaxLength(NotificationOutbox.AddressMaxLength);
            email.Property(e => e.Kind).HasMaxLength(NotificationOutbox.KindMaxLength);
            email.Property(e => e.Subject).HasMaxLength(NotificationOutbox.SubjectMaxLength);
            email.Property(e => e.TextBody).HasMaxLength(NotificationOutbox.BodyMaxLength);
            email.Property(e => e.MessageId).HasMaxLength(NotificationOutbox.MessageIdMaxLength);
            email.Property(e => e.InReplyTo).HasMaxLength(NotificationOutbox.MessageIdMaxLength);
            email.Property(e => e.ReplyTo).HasMaxLength(NotificationOutbox.AddressMaxLength);
            email.Property(e => e.Status).HasConversion<string>().HasMaxLength(10);
            email.Property(e => e.LastError).HasMaxLength(500);

            email.HasOne<Ticket>().WithMany().HasForeignKey(e => e.TicketId).OnDelete(DeleteBehavior.SetNull);
            email.HasOne<AppUser>().WithMany().HasForeignKey(e => e.RecipientUserId).OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_outbound_emails_users_recipient_user_id");
            email.HasOne<OutboundEmail>().WithMany().HasForeignKey(e => e.MergedIntoId).OnDelete(DeleteBehavior.SetNull);

            email.HasIndex(e => e.MessageId).IsUnique();

            // The sender's pick: what's waiting and due, oldest first.
            email.HasIndex(e => new { e.NextAttemptAt, e.Id })
                .HasDatabaseName("ix_outbound_emails_due")
                .HasFilter("status = 'Pending'");

            // Finding later emails that can merge into one being sent (same ticket and person, within the window).
            email.HasIndex(e => new { e.TicketId, e.RecipientAddress, e.CreatedAt })
                .HasDatabaseName("ix_outbound_emails_mergeable")
                .HasFilter("status = 'Pending' AND can_merge");

            // Claims that have run out (a sender that stopped).
            email.HasIndex(e => e.LockedUntil)
                .HasDatabaseName("ix_outbound_emails_claimed")
                .HasFilter("status = 'Sending'");
        });
    }

    private static SlaPolicy Policy(Priority priority, int firstResponse, int resolution) => new()
    {
        Priority = priority,
        FirstResponseMinutes = firstResponse,
        ResolutionMinutes = resolution,
        UsesBusinessHours = true,
        AtRiskPercent = 75,
    };

    private static IdentityRole<Guid> Role(string id, string name) => new()
    {
        Id = Guid.Parse(id),
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id,
    };
}
